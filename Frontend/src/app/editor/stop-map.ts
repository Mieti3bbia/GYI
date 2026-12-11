import {
  afterNextRender,
  Component,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  input,
  signal,
  viewChild,
  ViewEncapsulation,
} from '@angular/core';
import { divIcon, latLngBounds, layerGroup, map, marker, tileLayer } from 'leaflet';
import type { Map as LeafletMap } from 'leaflet';
import type { FixedStop } from '../api/itineraries-api';

@Component({
  selector: 'app-stop-map',
  encapsulation: ViewEncapsulation.None,
  template: `
    <div #surface class="stop-map" role="region" aria-label="Mappa delle tappe"></div>
    @if (tilesUnavailable()) {
      <p class="error" role="status">Carta geografica momentaneamente non disponibile.</p>
    }
  `,
  styles: `
    app-stop-map { display: block; min-width: 0; }
    .stop-map { height: 24rem; max-width: 100%; background: #e5ebe1; }
    .stop-map__marker {
      display: grid;
      place-items: center;
      border: 2px solid white;
      border-radius: 50%;
      color: white;
      background: #19543c;
      font: 700 0.8rem system-ui, sans-serif;
    }
  `,
})
export class StopMap {
  readonly stops = input.required<readonly FixedStop[]>();
  protected readonly tilesUnavailable = signal(false);
  private readonly surface = viewChild.required<ElementRef<HTMLElement>>('surface');
  private readonly instance = signal<LeafletMap | null>(null);
  private readonly markers = layerGroup();
  private readonly destroyRef = inject(DestroyRef);

  constructor() {
    afterNextRender(() => {
      const element = this.surface().nativeElement;
      const instance = map(element, { scrollWheelZoom: false }).setView([42.6, 12.45], 6);
      instance.attributionControl.setPrefix(false);
      const tiles = tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: 19,
        attribution: '© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
      });
      tiles.on('tileerror', () => this.tilesUnavailable.set(true));
      tiles.on('tileload', () => this.tilesUnavailable.set(false));
      tiles.addTo(instance);
      this.markers.addTo(instance);
      this.instance.set(instance);
      const resize = new ResizeObserver(() => instance.invalidateSize({ pan: false }));
      resize.observe(element);
      this.destroyRef.onDestroy(() => {
        resize.disconnect();
        instance.remove();
      });
    });

    effect(() => {
      const instance = this.instance();
      const stops = this.stops();
      if (!instance) return;
      this.markers.clearLayers();
      for (const [index, stop] of stops.entries()) {
        const label = document.createElement('span');
        label.textContent = stop.name;
        marker([stop.latitude, stop.longitude], {
          icon: divIcon({
            className: 'stop-map__marker',
            html: String(index + 1),
            iconSize: [29, 29],
            iconAnchor: [14, 14],
          }),
          title: stop.name,
        })
          .bindTooltip(label)
          .addTo(this.markers);
      }
      if (stops.length) {
        instance.fitBounds(
          latLngBounds(stops.map((stop) => [stop.latitude, stop.longitude])),
          { padding: [40, 40], maxZoom: 13, animate: false },
        );
      } else {
        instance.setView([42.6, 12.45], 6, { animate: false });
      }
    });
  }
}
