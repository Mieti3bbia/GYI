import { latLngBounds } from 'leaflet';
import type { LatLngTuple, Map as LeafletMap, Point } from 'leaflet';
import type { MapStop } from './map-stop';

export interface PinEntry {
  stop: MapStop;
  point: LatLngTuple;
  number: string;
}

export type StopGroup = ReturnType<typeof groupStops>[number];

// At Italian latitudes 3.5 projected degrees span about 280 km on the short side.
const overviewSpan = 3.5;
const regionalDistance = 200_000;

export function groupStops(map: LeafletMap, entries: PinEntry[], zoom: number, shortSide: number) {
  const overview =
    shortSide >= map.project([0, overviewSpan], zoom).x - map.project([0, 0], zoom).x;
  const groups: { firstPixel: Point; entries: PinEntry[] }[] = [];
  for (const entry of entries) {
    const pixel = map.project(entry.point, zoom);
    const group = groups.find(({ firstPixel, entries: [first] }) => {
      const gap = pixel.distanceTo(firstPixel);
      // At regional scale only combine locations that are almost coincident.
      if (!overview) return gap < 4;
      return gap < 36 || map.distance(first.point, entry.point) <= regionalDistance;
    });
    if (group) group.entries.push(entry);
    else groups.push({ firstPixel: pixel, entries: [entry] });
  }

  const pins = groups.map(({ entries }) => {
    const center = latLngBounds(entries.map(({ point }) => point)).getCenter();
    const point: LatLngTuple = [center.lat, center.lng];
    return {
      entries,
      point,
      pixel: map.project(point, zoom),
      compact: false,
      angle: 0,
      anchor: [13, 29] as [number, number],
    };
  });

  // Turn only the heads of crowded pins. Their tips stay at the original coordinates.
  const heads: { x: number; y: number }[] = [];
  // Place clusters first, then work north to south so a southern pin can point up.
  const placementOrder = [...pins].sort(
    (a, b) => b.entries.length - a.entries.length || a.pixel.y - b.pixel.y,
  );
  for (const pin of placementOrder) {
    const { pixel } = pin;
    const neighbors = pins.filter((other) => other !== pin && pixel.distanceTo(other.pixel) < 44);
    pin.compact = neighbors.length > 0;
    const angles =
      pin.compact && pin.entries.length === 1 ? [0, 180, 90, -90, 45, -45, 135, -135] : [0];
    const radius = pin.compact ? 16 : 20;
    let best = -1;
    let head = { x: pixel.x, y: pixel.y - radius };
    for (const angle of angles) {
      const radians = (angle * Math.PI) / 180;
      const x = pixel.x + radius * Math.sin(radians);
      const y = pixel.y - radius * Math.cos(radians);
      // Leave room for both nearby coordinates and the numbers already placed.
      const gap = Math.min(
        ...heads.map((other) => Math.hypot(x - other.x, y - other.y)),
        ...neighbors.map((other) => Math.hypot(x - other.pixel.x, y - other.pixel.y) + 12),
      );
      if (gap > best) {
        best = gap;
        head = { x, y };
        pin.angle = angle;
      }
      if (gap >= 26) break;
    }
    heads.push(head);
    pin.anchor = [13 + pixel.x - head.x, 13 + pixel.y - head.y];
  }
  return pins;
}
