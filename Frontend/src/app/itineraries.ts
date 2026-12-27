import type { EconomicStopSegment, ItinerarySummary } from './api/itinerary';

export function filterByTitle(items: readonly ItinerarySummary[], search: string) {
  const query = search.trim().toLocaleLowerCase('it');
  return items.filter(({ title }) => title.toLocaleLowerCase('it').includes(query));
}

export function sameSegment(left: EconomicStopSegment, right: EconomicStopSegment): boolean {
  return (
    left.departureStopId === right.departureStopId && left.arrivalStopId === right.arrivalStopId
  );
}

/** Match the direction as well as both endpoints, even after stops have been reordered. */
export function findSegment<T extends EconomicStopSegment>(
  segments: readonly T[],
  stop: EconomicStopSegment,
) {
  return segments.find((segment) => sameSegment(segment, stop));
}
