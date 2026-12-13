import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
  model,
  output,
  signal,
  untracked,
  viewChild,
  ViewEncapsulation,
} from '@angular/core';
import {
  control,
  divIcon,
  latLngBounds,
  layerGroup,
  map,
  marker,
  Point,
  polyline,
  popup,
  tileLayer,
} from 'leaflet';
import type { LatLngBounds, LatLngTuple, Map as LeafletMap, Marker } from 'leaflet';
import type { FixedStop, Segment } from '../api/itineraries-api';
import { StopCard } from '../home/stop-card';
import { type Place, stopSource, wikipediaReference } from '../home/stop-reference';
import { UiIcon } from '../ui/ui-icon';
import { groupStops, type PinEntry } from './stop-groups';

const italy: LatLngTuple = [42.6, 12.45];
const routeMinZoom = 3;
// Leave space for the controls on the right, including on narrow screens.
const routePadding = {
  paddingTopLeft: new Point(32, 54),
  paddingBottomRight: new Point(80, 54),
};
export type MapStop = Place &
  Pick<FixedStop, 'id' | 'latitude' | 'longitude'> & { optional?: boolean };
export type MapCoordinates = Pick<MapStop, 'latitude' | 'longitude'>;
interface MarkerPreview {
  place: Place;
  left: number;
  top: number;
  width: number;
  tip: number;
  below: boolean;
}

function pinIcon(label: string, modifier = '', compactAnchor?: [number, number]) {
  return divIcon({
    className: 'route-map__marker' + modifier + (compactAnchor ? ' route-map__compact' : ''),
    html: `<span>${label}</span>`,
    iconSize: compactAnchor ? [26, 30] : [34, 39],
    iconAnchor: compactAnchor ?? [17, 38],
  });
}

/** Converts usable coordinates to Leaflet's latitude-longitude order. */
function position(stop: MapCoordinates): LatLngTuple | null {
  const { latitude, longitude } = stop;
  return Number.isFinite(latitude) &&
    Number.isFinite(longitude) &&
    Math.abs(latitude) <= 90 &&
    Math.abs(longitude) <= 180
    ? [latitude, longitude]
    : null;
}

/** Draws a route and supports positioning an experience within a selected segment. */
@Component({
  selector: 'app-route-map',
  imports: [UiIcon, StopCard],
  host: { '(document:keydown.escape)': 'escape()' },
  templateUrl: './route-map.html',
  styleUrls: ['./route-map.css', './route-legend.css', './map-clusters.css'],
  encapsulation: ViewEncapsulation.None,
})
export class RouteMap {
  readonly stops = input.required<readonly MapStop[]>();
  readonly activeStopId = model<string | null>(null);
  readonly area = input('Italia');
  readonly focusedSegment = input<Pick<Segment, 'departureStopId' | 'arrivalStopId'> | null>(null);
  readonly proposedStop = input<(MapCoordinates & Pick<MapStop, 'name'>) | null>(null);
  readonly catalogPreview = input<MapStop | null>(null);
  readonly allowPlacement = input(false);
  readonly stopSelected = output<string>();
  readonly positionSelected = output<MapCoordinates>();
  protected readonly fullscreen = signal(false);
  protected readonly preview = signal<MarkerPreview | null>(null);
  protected readonly hasExperiences = computed(() => this.stops().some((stop) => stop.optional));

  private readonly surface = viewChild<ElementRef<HTMLElement>>('surface');
  private readonly destroyRef = inject(DestroyRef);
  private readonly instance = signal<LeafletMap | null>(null);
  private readonly viewport = signal<LatLngBounds | null>(null);
  // Keep the experience preview separate so a coordinate edit can update just that overlay.
  private readonly route = layerGroup();
  private readonly lines = layerGroup();
  private readonly proposalLayer = layerGroup();
  private readonly zoom = signal(0);
  private readonly shortSide = signal(0);
  private readonly groups = computed(() => {
    const instance = this.instance();
    if (!instance) return [];
    let fixedNumber = 0;
    const entries: PinEntry[] = [];
    for (const { stop, point } of this.locatedStops()) {
      const number = stop.optional ? '+' : String(++fixedNumber);
      if (point) entries.push({ stop, point, number });
    }
    return groupStops(instance, entries, this.zoom(), this.shortSide());
  });
  private readonly markers = new Map<Marker, PinEntry[]>();
  private readonly locatedStops = computed(() =>
    this.stops().map((stop) => ({ stop, point: position(stop) })),
  );
  // Only a change to the fixed itinerary should reset the visitor's zoom and pan.
  private readonly fixedStops = computed(() => this.stops().filter((stop) => !stop.optional), {
    equal: (a, b) =>
      a.length === b.length &&
      a.every(
        (stop, i) =>
          stop.id === b[i].id &&
          stop.latitude === b[i].latitude &&
          stop.longitude === b[i].longitude,
      ),
  });
  // Keep the fixed leg intact while an optional detour lies outside the visible map.
  private readonly visibleRoute = computed(() => {
    const stops = this.locatedStops();
    if (!this.hasExperiences()) return stops;
    const bounds = this.viewport();
    return stops.filter(({ stop, point }) => !stop.optional || (point && bounds?.contains(point)));
  });
  protected readonly outsideCount = computed(
    () => this.locatedStops().length - this.visibleRoute().length,
  );
  private readonly proposedPoint = computed(() => {
    const proposal = this.proposedStop();
    return proposal && position(proposal);
  });
  private readonly catalogPoint = computed(() => {
    const stop = this.catalogPreview();
    return stop && position(stop);
  });
  protected readonly segmentPoints = computed(() => {
    const segment = this.focusedSegment();
    if (!segment) return null;
    const stops = this.locatedStops();
    const from = stops.find(({ stop }) => stop.id === segment.departureStopId)?.point;
    const to = stops.find(({ stop }) => stop.id === segment.arrivalStopId)?.point;
    return from && to ? [from, to] : null;
  });
  protected readonly tilesUnavailable = signal(false);

  constructor() {
    // Leaflet binds to the rendered surface and is released with the component.
    afterNextRender(() => {
      const element = this.surface()?.nativeElement;
      if (!element) return;

      const instance = map(element, {
        zoomControl: false,
        scrollWheelZoom: true,
        zoomSnap: 0.25,
        minZoom: routeMinZoom,
      }).setView(italy, 6);
      instance.attributionControl.setPrefix(false);
      instance.on('movestart zoomstart', () => this.preview.set(null));
      this.zoom.set(instance.getZoom());
      instance.on('zoomend', () => this.zoom.set(instance.getZoom()));
      instance.on('moveend', () => this.viewport.set(instance.getBounds()));
      control
        .zoom({ position: 'bottomright', zoomInTitle: 'Ingrandisci', zoomOutTitle: 'Riduci' })
        .addTo(instance);

      const tiles = tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: 19,
        className: 'route-map__tiles',
        attribution:
          '© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap contributors</a>',
      });
      let tileLoaded = false;
      tiles.on('tileload', () => {
        tileLoaded = true;
        this.tilesUnavailable.set(false);
      });
      tiles.on('load', () => this.tilesUnavailable.set(!tileLoaded));
      tiles.addTo(instance);

      instance.on('click', ({ latlng }) => {
        if (!this.allowPlacement() || !this.segmentPoints()) return;
        // Wrap coordinates from repeated map worlds before returning them to the operator form.
        const { lat, lng } = latlng.wrap();
        this.positionSelected.emit({
          latitude: Number(lat.toFixed(6)),
          longitude: Number(lng.toFixed(6)),
        });
      });
      this.lines.addTo(instance);
      this.route.addTo(instance);
      this.proposalLayer.addTo(instance);
      const shortSide = () => Math.min(instance.getSize().x, instance.getSize().y);
      this.shortSide.set(shortSide());
      this.instance.set(instance);
      const resize = new ResizeObserver(() => {
        if (!element.clientWidth || !element.clientHeight) return;
        const previous = this.shortSide();
        instance.invalidateSize({ animate: false });
        const size = shortSide();
        this.shortSide.set(size);
        // Keep the geographic scale consistent when entering and leaving fullscreen.
        if (previous && size && size !== previous) {
          instance.setZoom(instance.getZoom() + Math.log2(size / previous), { animate: false });
        }
        this.viewport.set(instance.getBounds());
      });
      resize.observe(element);
      this.destroyRef.onDestroy(() => {
        resize.disconnect();
        instance.remove();
      });
    });

    effect(() => {
      const instance = this.instance();
      this.fixedStops();
      const segmentPoints = this.segmentPoints();
      if (!instance) return;
      instance.setMinZoom(segmentPoints ? 0 : routeMinZoom);
      untracked(() => this.center());
    });

    effect(() => {
      const stops = this.visibleRoute();
      const segmentPoints = this.segmentPoints();
      this.lines.clearLayers();
      const legs: LatLngTuple[][] = [];
      const experienceLegs: LatLngTuple[][] = [];
      const anchors = new Map<string, LatLngTuple>();
      for (const { entries, point } of this.groups()) {
        for (const { stop } of entries) anchors.set(stop.id, point);
      }
      stops.forEach(({ stop }, index) => {
        const next = stops[index + 1]?.stop;
        const from = anchors.get(stop.id);
        const to = next && anchors.get(next.id);
        if (!from || !to || from === to) return;
        const target = stop.optional || next.optional ? experienceLegs : legs;
        target.push([from, to]);
      });
      if (legs.length || experienceLegs.length) {
        polyline([...legs, ...experienceLegs], {
          color: '#ffffff',
          weight: 9,
          opacity: 0.94,
          interactive: false,
        }).addTo(this.lines);
      }
      if (legs.length) {
        polyline(legs, {
          color: segmentPoints ? '#839a8a' : '#365bd8',
          weight: 4,
          opacity: 1,
          interactive: false,
        }).addTo(this.lines);
      }
      if (experienceLegs.length) {
        polyline(experienceLegs, {
          color: '#7b58b9',
          weight: 4,
          dashArray: '5 7',
          interactive: false,
        }).addTo(this.lines);
      }
      if (segmentPoints) {
        polyline(segmentPoints, {
          color: '#19654d',
          weight: 5,
          opacity: 1,
          interactive: false,
        }).addTo(this.lines);
      }
    });

    effect(() => {
      const instance = this.instance();
      const groups = this.groups();
      const segment = this.focusedSegment();
      const segmentPoints = this.segmentPoints();
      if (!instance) return;
      this.preview.set(null);
      instance.closePopup();
      this.route.clearLayers();
      this.markers.clear();
      for (const { entries, point, compact, anchor, angle } of groups) {
        const { stop, number } = entries[0];
        if (entries.length > 1) {
          const label =
            `Mostra ${entries.length} tappe vicine` +
            (entries.some((entry) => entry.stop.optional)
              ? ', incluse esperienze facoltative'
              : '');
          const pin = marker(point, {
            title: label,
            icon: divIcon({
              className: 'route-map__cluster' + (compact ? ' route-map__compact' : ''),
              html: String(entries.length),
              iconSize: compact ? [26, 25] : [34, 32],
              iconAnchor: compact ? [13, 25] : [17, 32],
            }),
          }).addTo(this.route);
          pin.getElement()?.setAttribute('aria-label', label);
          pin.on('click', () => this.expandGroup(instance, entries));
          this.markers.set(pin, entries);
          continue;
        }
        const pinClass = stop.optional ? ' route-map__marker--optional' : '';
        const pin = marker(point, {
          icon: pinIcon(number, pinClass, compact ? anchor : undefined),
        }).addTo(this.route);
        if (angle) pin.getElement()?.style.setProperty('--pin-angle', angle + 'deg');
        const label = stop.optional ? 'Esperienza opzionale' : 'Tappa ' + number;
        this.bindPreview(instance, pin, stop, `${label}. ${stop.name}`);
        pin.on('click', () => this.selectStop(stop));
        if (
          segmentPoints &&
          stop.id !== segment?.departureStopId &&
          stop.id !== segment?.arrivalStopId
        )
          pin.getElement()?.classList.add('route-map__marker--context');
        this.markers.set(pin, entries);
      }
    });

    effect(() => {
      const instance = this.instance();
      const segment = this.segmentPoints();
      const proposal = this.proposedStop();
      const catalogStop = this.catalogPreview();
      const point = this.catalogPoint() ?? this.proposedPoint();
      const stop = catalogStop ?? proposal;
      this.preview.set(null);
      this.proposalLayer.clearLayers();
      if (!instance || !stop || !point) return;

      // Historical proposals can still be located after their original segment is gone.
      if (segment && !catalogStop) {
        const [departure, arrival] = segment;
        polyline([departure, point, arrival], {
          color: '#a45221',
          weight: 4,
          opacity: 1,
          dashArray: '7 7',
          interactive: false,
        }).addTo(this.proposalLayer);
      }
      const pin = marker(point, {
        icon: catalogStop
          ? pinIcon('↗', ' route-map__marker--catalog')
          : pinIcon('+', ' route-map__marker--proposal'),
        zIndexOffset: 1000,
      }).addTo(this.proposalLayer);
      this.bindPreview(
        instance,
        pin,
        stop,
        catalogStop ? `Apri la fonte di ${stop.name}` : `Tappa proposta. ${stop.name}`,
      );
      if (catalogStop) pin.on('click', () => this.openSource(catalogStop));
      if (!this.allowPlacement() || !instance.getBounds().contains(point)) this.center();
    });

    effect(() => {
      const activeId = this.activeStopId();
      this.groups();
      this.focusedSegment();
      this.markers.forEach((entries, pin) => {
        const active = entries.some(({ stop }) => stop.id === activeId);
        const element = pin.getElement();
        element?.classList.toggle('route-map__marker--active', active);
        if (entries.length === 1) element?.setAttribute('aria-pressed', String(active));
      });
    });

    effect(() => {
      const instance = this.instance();
      const id = this.activeStopId();
      if (!instance || !id) return;
      const stop = this.fixedStops().find((stop) => stop.id === id);
      const point = stop && position(stop);
      if (point && !instance.getBounds().pad(-0.14).contains(point)) {
        instance.panTo(point, { animate: false });
      }
    });
  }

  protected syncFullscreen(frame: HTMLElement): void {
    this.fullscreen.set(document.fullscreenElement === frame);
  }

  protected async toggleFullscreen(frame: HTMLElement): Promise<void> {
    this.preview.set(null);
    if (this.fullscreen()) {
      if (document.fullscreenElement === frame) await document.exitFullscreen();
      else this.fullscreen.set(false);
      return;
    }
    if (document.fullscreenEnabled) {
      try {
        await frame.requestFullscreen();
        return;
      } catch {
        // Embedded browsers can reject fullscreen even when the API is present.
      }
    }
    this.fullscreen.set(true);
  }

  protected escape(): void {
    this.preview.set(null);
    if (!document.fullscreenElement) this.fullscreen.set(false);
  }

  private expandGroup(instance: LeafletMap, entries: PinEntry[]): void {
    const bounds = latLngBounds(entries.map((entry) => entry.point));
    if (
      instance.getZoom() < instance.getMaxZoom() &&
      !bounds.getNorthEast().equals(bounds.getSouthWest())
    ) {
      const padding = routePadding.paddingTopLeft.add(routePadding.paddingBottomRight);
      if (instance.getBoundsZoom(bounds, false, padding) > instance.getZoom()) {
        instance.fitBounds(bounds, { ...routePadding, animate: false });
      } else {
        instance.setView(bounds.getCenter(), instance.getZoom() + 1, { animate: false });
      }
      return;
    }

    // Some experiences share the same coordinates even at maximum zoom.
    const list = document.createElement('div');
    list.className = 'route-map__choices';
    for (const { stop, number } of entries) {
      const choice = document.createElement('button');
      choice.type = 'button';
      choice.textContent = `${number} · ${stop.name}`;
      choice.addEventListener('click', () => {
        instance.closePopup();
        this.selectStop(stop);
      });
      list.append(choice);
    }
    popup({ maxWidth: 240, maxHeight: 140 })
      .setLatLng(entries[0].point)
      .setContent(list)
      .openOn(instance);
    list.querySelector('button')?.focus({ preventScroll: true });
  }

  private selectStop(stop: MapStop): void {
    this.activeStopId.set(stop.id);
    this.openSource(stop);
    this.stopSelected.emit(stop.id);
  }

  private openSource(stop: Place): void {
    this.preview.set(null);
    const url = stopSource(stop.sourceUrl) ?? wikipediaReference(stop).url;
    window.open(url.href, '_blank', 'noopener,noreferrer');
  }

  private bindPreview(instance: LeafletMap, pin: Marker, place: Place, label: string): void {
    const element = pin.getElement();
    if (!element) return;
    element.setAttribute('aria-label', label);
    const show = () => {
      const bounds = instance.getContainer().getBoundingClientRect();
      const marker = element.getBoundingClientRect();
      const x = marker.left + marker.width / 2 - bounds.left;
      const width = Math.min(256, bounds.width - 16);
      const left = Math.max(8, Math.min(x - width / 2, bounds.width - width - 8));
      const above = marker.top - bounds.top;
      const below = above < 175 && bounds.bottom - marker.bottom > above;
      const top = below ? marker.bottom - bounds.top + 7 : above - 7;
      this.preview.set({ place, width, left, top, below, tip: x - left });
    };
    const hide = () => this.preview.set(null);
    element.addEventListener('pointerenter', (event) => {
      if (event.pointerType === 'mouse') show();
    });
    element.addEventListener('pointerleave', hide);
    element.addEventListener('focus', show);
    element.addEventListener('blur', hide);
  }

  /** Fits the selected segment and preview, or the full route when no segment is focused. */
  protected center(includeExperiences = false): void {
    const instance = this.instance();
    if (!instance) return;
    const catalogPoint = this.catalogPoint();
    if (catalogPoint) {
      instance.setView(catalogPoint, 13, { animate: false });
      return;
    }
    const segment = this.segmentPoints();
    const point = this.proposedPoint();
    const routePoints =
      segment ??
      this.locatedStops()
        .filter(({ stop }) => includeExperiences || !stop.optional)
        .flatMap(({ point }) => (point ? [point] : []));
    const points = point ? [...routePoints, point] : routePoints;
    if (points.length) {
      const bounds = latLngBounds(points);
      const singleLocation = bounds.getNorthEast().equals(bounds.getSouthWest());
      instance.fitBounds(bounds, {
        ...routePadding,
        maxZoom: singleLocation ? 13 : 18,
        animate: false,
      });
    } else {
      instance.setView(italy, 6, { animate: false });
    }
  }
}
