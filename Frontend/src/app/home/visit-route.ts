import { withRating } from '../api/experiences';
import type {
  EconomicStop,
  EconomicStopSegment,
  ExperiencePackage,
  ItineraryDetail,
  VisitSelection,
} from '../api/itinerary';

/** Reuse the anonymous link while the visit order, package versions and comparison prices stay the same. */
export interface ShareSelection extends VisitSelection {
  currentRevisions: number[];
}

function sameOrder<T>(a: T[], b: T[]): boolean {
  return a.length === b.length && a.every((value, index) => value === b[index]);
}

export function sameSelection(a: ShareSelection, b: ShareSelection): boolean {
  return (
    sameOrder(a.experienceIds, b.experienceIds) &&
    sameOrder(a.packageIds, b.packageIds) &&
    sameOrder(a.currentRevisions, b.currentRevisions) &&
    sameOrder(a.originalRevisions, b.originalRevisions)
  );
}

/** Take the server's new catalog order when eligibility or ranking changes, including an empty leg. */
export function refreshVariants(
  current: ItineraryDetail,
  incoming: ItineraryDetail,
): ItineraryDetail {
  const previous = current.variants ?? [];
  const incomingById = new Map((incoming.variants ?? []).map((item) => [item.id, item]));
  if (
    previous.length !== incomingById.size ||
    previous.some((item) => {
      const latest = incomingById.get(item.id);
      return !latest || latest.position !== item.position;
    }) ||
    incoming.segments?.some(
      (leg, index) => leg.rankingEnabled !== current.segments?.[index]?.rankingEnabled,
    )
  )
    return incoming;

  const variants = previous.map((item) => {
    const latest = incomingById.get(item.id)!;
    const rated = withRating(item, latest);
    const hours = latest.cancellationDeadlineHours;
    return (hours ?? null) === (item.cancellationDeadlineHours ?? null)
      ? rated
      : { ...rated, cancellationDeadlineHours: hours };
  });
  return sameOrder(variants, previous)
    ? current
    : { ...current, variants, packages: incoming.packages };
}

/** Match both endpoints of a directed segment and preserve the original catalog order. */
function bySegment<T extends EconomicStopSegment>(items: readonly T[]) {
  const departures = new Map<string, T[]>();
  for (const item of items) {
    const group = departures.get(item.departureStopId);
    if (group) group.push(item);
    else departures.set(item.departureStopId, [item]);
  }
  return (from: string, to: string | undefined) =>
    departures.get(from)?.filter((item) => item.arrivalStopId === to) ?? [];
}

export function routeLegs(detail: ItineraryDetail | null) {
  if (!detail) return [];
  const variantsFor = bySegment(detail.variants ?? []);
  const packagesFor = bySegment(
    detail.packages?.filter((offer) => offer.status === 'approved') ?? [],
  );
  return detail.stops.map((stop, index) => {
    const next = detail.stops[index + 1];
    const variants = variantsFor(stop.id, next?.id);
    const packages = packagesFor(stop.id, next?.id);
    const variantsById = new Map(variants.map((item) => [item.id, item]));
    return { stop, next, variants, packages, variantsById };
  });
}

/** Bundled stops appear in the route but only the package itself is a charge. */
export function selectLeg(
  leg: ReturnType<typeof routeLegs>[number],
  selection: readonly string[],
  packages: readonly ExperiencePackage[],
) {
  // The insertion order of the selection is the visit order, independent of a live ranking.
  const selected = selection.flatMap((id) => leg.variantsById.get(id) ?? []);
  const chosenPackages = packages
    .filter((offer) => leg.packages.includes(offer))
    .map((offer) => ({
      offer,
      members: offer.experienceIds.flatMap((id) => leg.variantsById.get(id) ?? []),
    }));
  return { ...leg, selected, chosenPackages };
}

/** Sum rounded cents and count only paid choices in the average. */
export function visitCosts(selected: readonly (EconomicStop | ExperiencePackage)[]) {
  const paid = selected.filter(({ price }) => price > 0);
  const cents = paid.reduce((total, stop) => total + Math.round(stop.price * 100), 0);
  const total = cents / 100;
  const averagePaid = paid.length ? cents / paid.length / 100 : 0;
  return { total, average: selected.length ? averagePaid : null };
}
