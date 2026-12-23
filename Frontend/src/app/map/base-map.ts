import type { WritableSignal } from '@angular/core';
import { control, tileLayer, type Map } from 'leaflet';

/** Common zoom controls, attribution and tile feedback for route and activity maps. */
export function addBaseMap(instance: Map, tilesUnavailable: WritableSignal<boolean>) {
  instance.attributionControl.setPrefix(false);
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
    tilesUnavailable.set(false);
  });
  tiles.on('load', () => tilesUnavailable.set(!tileLoaded));
  tiles.addTo(instance);
}
