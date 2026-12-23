import type { LatLngTuple } from 'leaflet';
import type { FixedStop } from '../api/itinerary';
import type { Place } from '../stops/stop-reference';

export type MapStop = Place &
  Pick<FixedStop, 'id' | 'latitude' | 'longitude'> & { optional?: boolean };
export type MapCoordinates = Pick<MapStop, 'latitude' | 'longitude'>;

/** Converts usable coordinates to Leaflet's latitude-longitude order. */
export function position(stop: MapCoordinates): LatLngTuple | null {
  const { latitude, longitude } = stop;
  return Number.isFinite(latitude) &&
    Number.isFinite(longitude) &&
    Math.abs(latitude) <= 90 &&
    Math.abs(longitude) <= 180
    ? [latitude, longitude]
    : null;
}

export function sameRoute(a: readonly MapStop[], b: readonly MapStop[]): boolean {
  return (
    a.length === b.length &&
    a.every(
      (stop, i) =>
        stop.id === b[i].id && stop.latitude === b[i].latitude && stop.longitude === b[i].longitude,
    )
  );
}
