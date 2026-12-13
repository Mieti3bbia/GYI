import type { EconomicStopSegment, ItinerarySummary } from './api/itinerary';

export function filterByTitle(items: readonly ItinerarySummary[], search: string) {
  const query = search.trim().toLocaleLowerCase('it');
  return items.filter(({ title }) => title.toLocaleLowerCase('it').includes(query));
}

/** Match the direction as well as both endpoints, even after stops have been reordered. */
export function findSegment<T extends EconomicStopSegment>(
  segments: readonly T[],
  stop: EconomicStopSegment,
) {
  return segments.find(
    ({ departureStopId, arrivalStopId }) =>
      departureStopId === stop.departureStopId && arrivalStopId === stop.arrivalStopId,
  );
}
