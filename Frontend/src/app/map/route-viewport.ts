import { signal, type DestroyRef, type WritableSignal } from '@angular/core';
import {
  latLngBounds,
  map,
  type LatLngBounds,
  type LatLngTuple,
  type Map as LeafletMap,
} from 'leaflet';
import { addBaseMap } from './base-map';
import { routePadding } from './route-markers';

const italy: LatLngTuple = [42.6, 12.45];
export const routeMinZoom = 3;

/** Tracks Leaflet's scale and bounds, including the size change when toggling fullscreen. */
export class RouteViewport {
  readonly bounds = signal<LatLngBounds | null>(null);
  readonly zoom = signal(0);
  readonly shortSide = signal(0);

  create(
    element: HTMLElement,
    tilesUnavailable: WritableSignal<boolean>,
    closePreview: () => void,
  ): LeafletMap {
    const instance = map(element, {
      worldCopyJump: true,
      zoomControl: false,
      scrollWheelZoom: true,
      zoomSnap: 0.25,
      minZoom: routeMinZoom,
    }).setView(italy, 6);
    addBaseMap(instance, tilesUnavailable);
    instance.on('movestart zoomstart', closePreview);
    this.zoom.set(instance.getZoom());
    instance.on('zoomend', () => this.zoom.set(instance.getZoom()));
    instance.on('moveend', () => this.bounds.set(instance.getBounds()));
    this.shortSide.set(shorterSide(instance));
    return instance;
  }

  observe(element: HTMLElement, instance: LeafletMap, destroyRef: DestroyRef): void {
    const resize = new ResizeObserver(() => {
      if (!element.clientWidth || !element.clientHeight) return;
      const previous = this.shortSide();
      instance.invalidateSize({ animate: false });
      const size = shorterSide(instance);
      this.shortSide.set(size);
      // Keep the geographic scale consistent when entering and leaving fullscreen.
      if (previous && size && size !== previous) {
        instance.setZoom(instance.getZoom() + Math.log2(size / previous), { animate: false });
      }
      this.bounds.set(instance.getBounds());
    });
    resize.observe(element);
    destroyRef.onDestroy(() => {
      resize.disconnect();
      instance.remove();
    });
  }
}

function shorterSide(instance: LeafletMap): number {
  const { x, y } = instance.getSize();
  return Math.min(x, y);
}

export function fitRoute(instance: LeafletMap, points: LatLngTuple[]): void {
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
