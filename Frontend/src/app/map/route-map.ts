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
  latLngBounds,
  layerGroup,
  map,
  tileLayer,
  type LatLngBounds,
  type LatLngTuple,
} from 'leaflet';
import type { EconomicStopSegment } from '../api/itinerary';
import { StopCard } from '../stops/stop-card';
import { type Place, stopSource, wikipediaReference } from '../stops/stop-reference';
import { UiIcon } from '../ui/ui-icon';
import { type MapStop, type MapCoordinates, position, sameRoute } from './map-stop';
import { drawRouteLines } from './route-lines';
import { type MarkerPreview, RouteMarkers, routePadding } from './route-markers';
import { groupStops, type PinEntry } from './stop-groups';

const italy: LatLngTuple = [42.6, 12.45];
const routeMinZoom = 3;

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
  readonly focusedSegment = input<EconomicStopSegment | null>(null);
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
  private readonly markers = signal<RouteMarkers | null>(null);
  private readonly instance = computed(() => this.markers()?.instance ?? null);
  private readonly viewport = signal<LatLngBounds | null>(null);
  private readonly lines = layerGroup();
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
  private readonly locatedStops = computed(() =>
    this.stops().map((stop) => ({ stop, point: position(stop) })),
  );
  // Only a change to the fixed itinerary should reset the visitor's zoom and pan.
  private readonly fixedStops = computed(() => this.stops().filter((stop) => !stop.optional), {
    equal: sameRoute,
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
    afterNextRender(() => this.initializeMap());

    effect(() => {
      const instance = this.instance();
      this.fixedStops();
      const segmentPoints = this.segmentPoints();
      if (!instance) return;
      instance.setMinZoom(segmentPoints ? 0 : routeMinZoom);
      untracked(() => this.center());
    });

    effect(() =>
      drawRouteLines(this.lines, this.visibleRoute(), this.groups(), this.segmentPoints()),
    );

    effect(() => {
      const markers = this.markers();
      if (!markers) return;
      markers.draw(this.groups(), this.segmentPoints() ? this.focusedSegment() : null);
      markers.setActive(untracked(this.activeStopId));
    });

    effect(() => this.markers()?.setActive(this.activeStopId()));

    effect(() => {
      const markers = this.markers();
      if (!markers) return;
      const catalog = this.catalogPreview();
      const point = this.catalogPoint() ?? this.proposedPoint();
      const stop = catalog ?? this.proposedStop();
      markers.drawPreview(
        stop,
        point,
        this.segmentPoints(),
        catalog ? () => this.openSource(catalog) : undefined,
      );
      if (
        stop &&
        point &&
        (!this.allowPlacement() || !markers.instance.getBounds().contains(point))
      )
        this.center();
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

  private initializeMap(): void {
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
    const shortSide = () => Math.min(instance.getSize().x, instance.getSize().y);
    this.shortSide.set(shortSide());
    this.markers.set(
      new RouteMarkers(
        instance,
        (stop) => this.selectStop(stop),
        (preview) => this.preview.set(preview),
      ),
    );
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
