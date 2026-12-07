import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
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
  polyline,
  tileLayer,
} from 'leaflet';
import type { LatLngTuple, Map as LeafletMap, Marker } from 'leaflet';
import type { FixedStop, Segment } from '../api/itineraries-api';

const italy: LatLngTuple = [42.6, 12.45];
const routeMinZoom = 3;
type MapStop = Pick<FixedStop, 'id' | 'name' | 'latitude' | 'longitude'> & { optional?: boolean };
export type MapCoordinates = Pick<MapStop, 'latitude' | 'longitude'>;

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
  templateUrl: './route-map.html',
  styleUrl: './route-map.css',
  encapsulation: ViewEncapsulation.None,
})
export class RouteMap {
  readonly stops = input.required<readonly MapStop[]>();
  readonly activeStopId = input<string | null>(null);
  readonly area = input('Italia');
  readonly focusedSegment = input<Pick<Segment, 'departureStopId' | 'arrivalStopId'> | null>(null);
  readonly proposedStop = input<(MapCoordinates & Pick<MapStop, 'name'>) | null>(null);
  readonly allowPlacement = input(false);
  readonly stopSelected = output<string>();
  readonly positionSelected = output<MapCoordinates>();

  private readonly surface = viewChild<ElementRef<HTMLElement>>('surface');
  private readonly destroyRef = inject(DestroyRef);
  private readonly instance = signal<LeafletMap | null>(null);
  // Keep the experience preview separate so a coordinate edit can update just that overlay.
  private readonly route = layerGroup();
  private readonly proposalLayer = layerGroup();
  private readonly markers = new Map<string, Marker>();
  private readonly locatedStops = computed(() =>
    this.stops().map((stop) => ({ stop, point: position(stop) })),
  );
  private readonly proposedPoint = computed(() => {
    const proposal = this.proposedStop();
    return proposal && position(proposal);
  });
  private readonly segmentPoints = computed(() => {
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
        scrollWheelZoom: false,
        minZoom: routeMinZoom,
      }).setView(italy, 6);
      instance.attributionControl.setPrefix(false);
      control
        .zoom({ position: 'bottomright', zoomInTitle: 'Ingrandisci', zoomOutTitle: 'Riduci' })
        .addTo(instance);

      const tiles = tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: 19,
        className: 'route-map__tiles',
        attribution: '© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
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
      this.route.addTo(instance);
      this.proposalLayer.addTo(instance);
      this.instance.set(instance);
      const resize = new ResizeObserver(() => {
        instance.invalidateSize({ pan: false });
        this.center();
      });
      resize.observe(element);
      this.destroyRef.onDestroy(() => {
        resize.disconnect();
        instance.remove();
      });
    });

    effect(() => {
      const instance = this.instance();
      const stops = this.locatedStops();
      const segment = this.focusedSegment();
      const segmentPoints = this.segmentPoints();
      if (!instance) return;
      instance.setMinZoom(segmentPoints ? 0 : routeMinZoom);
      this.route.clearLayers();
      this.markers.clear();

      const legs: LatLngTuple[][] = [];
      stops.forEach(({ point }, index) => {
        const next = stops[index + 1]?.point;
        if (point && next) legs.push([point, next]);
      });
      if (legs.length) {
        polyline(legs, { color: '#ffffff', weight: 8, opacity: 0.92, interactive: false }).addTo(
          this.route,
        );
        polyline(legs, {
          color: segmentPoints ? '#839a8a' : '#19654d',
          weight: 4,
          opacity: 1,
          interactive: false,
        }).addTo(this.route);
      }
      if (segmentPoints) {
        polyline(segmentPoints, {
          color: '#19654d',
          weight: 5,
          opacity: 1,
          interactive: false,
        }).addTo(this.route);
      }

      let fixedNumber = 0;
      stops.forEach(({ stop, point }) => {
        const number = stop.optional ? '+' : String(++fixedNumber);
        if (!point) return;
        const label = document.createElement('span');
        label.textContent = stop.name;
        const pin = marker(point, {
          icon: divIcon({
            className: stop.optional
              ? 'route-map__marker route-map__marker--optional'
              : 'route-map__marker',
            html: number,
            iconSize: [29, 29],
            iconAnchor: [14, 14],
          }),
          title: stop.name,
        }).bindTooltip(label, { direction: 'top', offset: [0, -15] });
        pin.on('click', () => this.stopSelected.emit(stop.id)).addTo(this.route);
        const element = pin.getElement();
        element?.setAttribute(
          'aria-label',
          `${stop.optional ? 'Esperienza opzionale' : 'Tappa ' + number}. ${stop.name}`,
        );
        if (
          segmentPoints &&
          stop.id !== segment?.departureStopId &&
          stop.id !== segment?.arrivalStopId
        )
          element?.classList.add('route-map__marker--context');
        this.markers.set(stop.id, pin);
      });
      untracked(() => this.center());
    });

    effect(() => {
      const instance = this.instance();
      const segment = this.segmentPoints();
      const proposal = this.proposedStop();
      const point = this.proposedPoint();
      this.proposalLayer.clearLayers();
      if (!instance || !proposal || !point) return;

      // Historical proposals can still be located after their original segment is gone.
      if (segment) {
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
        icon: divIcon({
          className: 'route-map__marker route-map__marker--proposal',
          html: '+',
          iconSize: [33, 33],
          iconAnchor: [16, 16],
        }),
        title: proposal.name,
        zIndexOffset: 1000,
      }).addTo(this.proposalLayer);
      pin.getElement()?.setAttribute('aria-label', `Tappa proposta. ${proposal.name}`);
      if (!this.allowPlacement() || !instance.getBounds().contains(point)) this.center();
    });

    effect(() => {
      const instance = this.instance();
      const activeId = this.activeStopId();
      this.stops();
      if (!instance) return;
      this.markers.forEach((pin, id) => {
        pin.getElement()?.classList.toggle('route-map__marker--active', id === activeId);
        if (id === activeId) {
          instance.panTo(pin.getLatLng(), { animate: false });
          pin.openTooltip();
        } else {
          pin.closeTooltip();
        }
      });
    });
  }

  /** Fits the selected segment and preview, or the full route when no segment is focused. */
  protected center(): void {
    const instance = this.instance();
    if (!instance) return;
    const segment = this.segmentPoints();
    const point = this.proposedPoint();
    const routePoints = segment ?? Array.from(this.markers.values(), (pin) => pin.getLatLng());
    const points = point ? [...routePoints, point] : routePoints;
    if (points.length) {
      instance.fitBounds(latLngBounds(points), { padding: [54, 54], maxZoom: 13, animate: false });
    } else {
      instance.setView(italy, 6, { animate: false });
    }
  }
}
