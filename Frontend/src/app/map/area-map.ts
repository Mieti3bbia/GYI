import {
  afterNextRender,
  Component,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
  output,
  signal,
  viewChild,
  ViewEncapsulation,
} from '@angular/core';
import {
  circle,
  divIcon,
  latLng,
  layerGroup,
  map,
  marker,
  polyline,
  type LatLng,
  type Map,
} from 'leaflet';
import type { ActivityArea, OpportunitySegment } from '../api/itinerary';
import { UiIcon } from '../ui/ui-icon';
import { addBaseMap } from './base-map';

@Component({
  selector: 'app-area-map',
  imports: [UiIcon],
  encapsulation: ViewEncapsulation.None,
  template: ` <div class="route-map area-map">
    <div
      class="route-map__surface route-map__surface--placement"
      #surface
      role="region"
      aria-label="Mappa del raggio di attività"
    ></div>
    <div class="route-map__controls">
      <button
        class="route-map__center"
        type="button"
        aria-label="Inquadra raggio"
        title="Inquadra raggio"
        (click)="fit()"
      >
        <app-ui-icon name="crosshair" />
      </button>
    </div>
    @if (tilesUnavailable()) {
      <p class="route-map__notice" role="status">Carta geografica non disponibile.</p>
    }
  </div>`,
  styleUrl: './base-map.css',
  styles: `
    app-area-map {
      display: block;
      min-width: 0;
    }
    .area-map {
      --route-map-min-height: clamp(16rem, 35dvh, 26rem);
      overflow: hidden;
      border-radius: 0.9rem;
    }
    .area-map .area-handle {
      border: 3px solid white;
      box-shadow: 0 1px 5px #14223c88;
      background: #244ed3;
      border-radius: 50%;
    }
    .area-map .area-edge {
      background: #fff;
      border: 4px solid #244ed3;
      cursor: ew-resize;
    }
  `,
})
export class AreaMap {
  readonly area = input.required<ActivityArea>();
  readonly segments = input.required<OpportunitySegment[]>();
  readonly highlighted = input<OpportunitySegment | null>(null);
  readonly changed = output<ActivityArea>();
  protected readonly tilesUnavailable = signal(false);
  private readonly surface = viewChild.required<ElementRef<HTMLElement>>('surface');
  private readonly destroyRef = inject(DestroyRef);
  private readonly instance = signal<Map | null>(null);
  private readonly routes = layerGroup();
  private readonly disk = circle([0, 0], {
    radius: 1,
    color: '#244ed3',
    weight: 2,
    fillOpacity: 0.14,
    interactive: false,
  });
  private readonly center = marker([0, 0], {
    draggable: true,
    title: 'Sposta il centro',
    icon: divIcon({ className: 'area-handle', iconSize: [24, 24] }),
  });
  private readonly edge = marker([0, 0], {
    draggable: true,
    title: 'Modifica il raggio',
    icon: divIcon({ className: 'area-handle area-edge', iconSize: [21, 21] }),
  });
  private dragging = false;
  private firstView = true;

  constructor() {
    afterNextRender(() => this.initialize());
    effect(() => {
      const instance = this.instance();
      const area = this.area();
      if (!instance || this.dragging) return;
      const point = latLng(area.latitude, area.longitude);
      // A radius larger than half the circumference already covers the globe.
      this.disk.setLatLng(point).setRadius(Math.min(area.radiusKm, 20016) * 1000);
      this.center.setLatLng(point);
      this.edge.setLatLng([point.lat, this.disk.getBounds().getEast()]);
      const bounds = instance.getBounds();
      if (
        this.firstView ||
        !bounds.pad(-0.06).contains(this.disk.getBounds()) ||
        this.disk.getBounds().getEast() - point.lng < (bounds.getEast() - bounds.getWest()) / 12
      ) {
        this.firstView = false;
        this.fit();
      }
    });
    effect(() => {
      this.routes.clearLayers();
      const highlight = this.highlighted();
      // Draw the focused leg last, even if several itineraries share the same segment.
      const segments = this.segments();
      const legs = highlight
        ? [...segments.filter((leg) => leg !== highlight), highlight]
        : segments;
      for (const leg of legs) {
        const active = leg === highlight;
        // Use the nearest copy of each endpoint across the date line.
        const start =
          leg.departureLon + 360 * Math.round((this.area().longitude - leg.departureLon) / 360);
        const end = leg.arrivalLon + 360 * Math.round((start - leg.arrivalLon) / 360);
        polyline(
          [
            [leg.departureLat, start],
            [leg.arrivalLat, end],
          ],
          {
            color: active ? '#6325af' : '#087557',
            weight: active ? 6 : 3,
            opacity: active ? 1 : highlight ? 0.24 : 0.75,
            interactive: false,
          },
        ).addTo(this.routes);
      }
    });
  }

  private initialize() {
    const element = this.surface().nativeElement;
    const instance = map(element, {
      worldCopyJump: true,
      zoomControl: false,
      zoomSnap: 0.25,
      minZoom: 0,
    }).setView([43, 13], 7);
    addBaseMap(instance, this.tilesUnavailable);
    this.disk.addTo(instance);
    this.routes.addTo(instance);
    this.center.addTo(instance);
    this.edge.addTo(instance);
    instance.on('click', ({ latlng }) => this.move(latlng));
    for (const handle of [this.center, this.edge]) {
      handle.on('dragstart', () => (this.dragging = true));
      handle.on('drag', () => {
        if (handle === this.center) {
          this.disk.setLatLng(handle.getLatLng());
          this.edge.setLatLng([handle.getLatLng().lat, this.disk.getBounds().getEast()]);
        } else this.disk.setRadius(this.center.getLatLng().distanceTo(handle.getLatLng()));
      });
      handle.on('dragend', () => {
        this.dragging = false;
        if (handle === this.center) this.move(handle.getLatLng());
        else
          this.changed.emit({
            ...this.area(),
            radiusKm: Math.max(0.1, Math.round(this.disk.getRadius() / 100) / 10),
          });
      });
    }
    const resize = new ResizeObserver(() => {
      if (element.clientWidth) instance.invalidateSize({ animate: false });
    });
    resize.observe(element);
    this.instance.set(instance);
    this.destroyRef.onDestroy(() => {
      resize.disconnect();
      instance.remove();
    });
  }
  private move(position: LatLng) {
    const { lat, lng } = position.wrap();
    this.changed.emit({ ...this.area(), latitude: +lat.toFixed(6), longitude: +lng.toFixed(6) });
  }
  protected fit() {
    this.instance()?.fitBounds(this.disk.getBounds(), {
      animate: false,
      padding: [32, 32],
      maxZoom: 17,
    });
  }
}
