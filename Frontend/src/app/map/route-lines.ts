import { polyline, type LatLngTuple, type LayerGroup } from 'leaflet';
import type { MapStop } from './map-stop';
import type { StopGroup } from './stop-groups';

/** Skip legs inside a cluster and draw the others between visible marker positions. */
export function drawRouteLines(
  lines: LayerGroup,
  stops: readonly { stop: MapStop }[],
  groups: readonly StopGroup[],
  segmentPoints: LatLngTuple[] | null,
): void {
  lines.clearLayers();
  const legs: LatLngTuple[][] = [];
  const experienceLegs: LatLngTuple[][] = [];
  const anchors = new Map<string, LatLngTuple>();
  for (const { entries, point } of groups) {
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
    }).addTo(lines);
  }
  if (legs.length) {
    polyline(legs, {
      color: segmentPoints ? '#839a8a' : '#365bd8',
      weight: 4,
      opacity: 1,
      interactive: false,
    }).addTo(lines);
  }
  if (experienceLegs.length) {
    polyline(experienceLegs, {
      color: '#7b58b9',
      weight: 4,
      dashArray: '5 7',
      interactive: false,
    }).addTo(lines);
  }
  if (segmentPoints) {
    polyline(segmentPoints, {
      color: '#19654d',
      weight: 5,
      opacity: 1,
      interactive: false,
    }).addTo(lines);
  }
}
