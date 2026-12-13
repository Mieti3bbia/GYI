import {
  divIcon,
  latLngBounds,
  layerGroup,
  marker,
  Point,
  polyline,
  popup,
  type LatLngTuple,
  type Map as LeafletMap,
  type Marker,
} from 'leaflet';
import type { EconomicStopSegment } from '../api/itinerary';
import type { Place } from '../stops/stop-reference';
import type { MapStop } from './map-stop';
import type { PinEntry, StopGroup } from './stop-groups';

// Leave space for the controls on the right, including on narrow screens.
export const routePadding = {
  paddingTopLeft: new Point(32, 54),
  paddingBottomRight: new Point(80, 54),
};

export interface MarkerPreview {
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

/** Owns the Leaflet markers, their popups and preview events for one map. */
export class RouteMarkers {
  private readonly route = layerGroup();
  private readonly proposalLayer = layerGroup();
  private readonly markers = new Map<Marker, PinEntry[]>();

  constructor(
    readonly instance: LeafletMap,
    private readonly selectStop: (stop: MapStop) => void,
    private readonly showPreview: (preview: MarkerPreview | null) => void,
  ) {
    this.route.addTo(instance);
    this.proposalLayer.addTo(instance);
  }

  draw(groups: readonly StopGroup[], segment: EconomicStopSegment | null): void {
    this.showPreview(null);
    this.instance.closePopup();
    this.route.clearLayers();
    this.markers.clear();
    for (const { entries, point, compact, anchor, angle } of groups) {
      const { stop, number } = entries[0];
      if (entries.length > 1) {
        const label =
          `Mostra ${entries.length} tappe vicine` +
          (entries.some((entry) => entry.stop.optional) ? ', incluse esperienze facoltative' : '');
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
        pin.on('click', () => this.expandGroup(entries));
        this.markers.set(pin, entries);
        continue;
      }
      const pinClass = stop.optional ? ' route-map__marker--optional' : '';
      const pin = marker(point, {
        icon: pinIcon(number, pinClass, compact ? anchor : undefined),
      }).addTo(this.route);
      if (angle) pin.getElement()?.style.setProperty('--pin-angle', angle + 'deg');
      const label = stop.optional ? 'Esperienza opzionale' : 'Tappa ' + number;
      this.bindPreview(pin, stop, `${label}. ${stop.name}`);
      pin.on('click', () => this.selectStop(stop));
      if (segment && stop.id !== segment.departureStopId && stop.id !== segment.arrivalStopId)
        pin.getElement()?.classList.add('route-map__marker--context');
      this.markers.set(pin, entries);
    }
  }

  setActive(activeId: string | null): void {
    this.markers.forEach((entries, pin) => {
      const active = entries.some(({ stop }) => stop.id === activeId);
      const element = pin.getElement();
      element?.classList.toggle('route-map__marker--active', active);
      if (entries.length === 1) element?.setAttribute('aria-pressed', String(active));
    });
  }

  /** Coordinate edits update the preview layer only. */
  drawPreview(
    stop: Place | null,
    point: LatLngTuple | null,
    segment: LatLngTuple[] | null,
    openCatalog?: () => void,
  ): void {
    this.showPreview(null);
    this.proposalLayer.clearLayers();
    if (!stop || !point) return;
    // Historical proposals can still be located after their original segment is gone.
    if (segment && !openCatalog) {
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
      icon: openCatalog
        ? pinIcon('↗', ' route-map__marker--catalog')
        : pinIcon('+', ' route-map__marker--proposal'),
      zIndexOffset: 1000,
    }).addTo(this.proposalLayer);
    this.bindPreview(
      pin,
      stop,
      openCatalog ? `Apri la fonte di ${stop.name}` : `Tappa proposta. ${stop.name}`,
    );
    if (openCatalog) pin.on('click', openCatalog);
  }

  private expandGroup(entries: PinEntry[]): void {
    const instance = this.instance;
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

  private bindPreview(pin: Marker, place: Place, label: string): void {
    const element = pin.getElement();
    if (!element) return;
    element.setAttribute('aria-label', label);
    const show = () => {
      const bounds = this.instance.getContainer().getBoundingClientRect();
      const marker = element.getBoundingClientRect();
      const x = marker.left + marker.width / 2 - bounds.left;
      const width = Math.min(256, bounds.width - 16);
      const left = Math.max(8, Math.min(x - width / 2, bounds.width - width - 8));
      const above = marker.top - bounds.top;
      const below = above < 175 && bounds.bottom - marker.bottom > above;
      const top = below ? marker.bottom - bounds.top + 7 : above - 7;
      this.showPreview({ place, width, left, top, below, tip: x - left });
    };
    const hide = () => this.showPreview(null);
    element.addEventListener('pointerenter', (event) => {
      if (event.pointerType === 'mouse') show();
    });
    element.addEventListener('pointerleave', hide);
    element.addEventListener('focus', show);
    element.addEventListener('blur', hide);
  }
}
