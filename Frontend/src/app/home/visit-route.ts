import type { EconomicStop, ExperiencePackage, ItineraryDetail } from '../api/itinerary';

/** Reuse the anonymous link while the visit order, package versions and comparison prices stay the same. */
export interface ShareSelection {
  experienceIds: string[];
  packageIds: string[];
  currentRevisions: number[];
  originalRevisions: number[];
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

/** Deadlines can change independently of package revisions. Keep the tourist's visit order. */
export function refreshDeadlines(
  current: ItineraryDetail,
  incoming: ItineraryDetail,
): ItineraryDetail {
  if (!current.variants?.length || !incoming.variants?.length) return current;
  const deadlines = new Map(
    incoming.variants.map((item) => [item.id, item.cancellationDeadlineHours ?? null]),
  );
  const variants = current.variants.map((item) => {
    const hours = deadlines.get(item.id);
    if (hours === undefined || hours === (item.cancellationDeadlineHours ?? null)) return item;
    return { ...item, cancellationDeadlineHours: hours };
  });
  return sameOrder(variants, current.variants)
    ? current
    : { ...current, variants, packages: incoming.packages };
}

/** Match both endpoints of each directed segment, preserving catalog order. */
export function routeLegs(detail: ItineraryDetail | null) {
  if (!detail) return [];
  const variantsByDeparture = new Map<string, EconomicStop[]>();
  for (const variant of detail.variants ?? []) {
    const variants = variantsByDeparture.get(variant.departureStopId);
    if (variants) variants.push(variant);
    else variantsByDeparture.set(variant.departureStopId, [variant]);
  }
  return detail.stops.map((stop, index) => {
    const next = detail.stops[index + 1];
    const variants =
      variantsByDeparture.get(stop.id)?.filter(({ arrivalStopId }) => arrivalStopId === next?.id) ??
      [];
    const packages = (detail.packages ?? []).filter(
      (offer) =>
        offer.status === 'approved' &&
        offer.departureStopId === stop.id &&
        offer.arrivalStopId === next?.id,
    );
    return { stop, next, variants, packages };
  });
}

/** Bundled stops appear in the route but only the package itself is a charge. */
export function selectLeg(
  leg: ReturnType<typeof routeLegs>[number],
  selection: ReadonlySet<string>,
  packages: readonly ExperiencePackage[],
) {
  const selected = leg.variants.filter(({ id }) => selection.has(id));
  const chosenPackages = packages.filter((offer) => leg.packages.includes(offer));
  const included = chosenPackages.flatMap((offer) =>
    offer.experienceIds.flatMap((id) => leg.variants.find((variant) => variant.id === id) ?? []),
  );
  return { ...leg, selected, chosenPackages, included };
}

/** Sum rounded cents and count only paid choices in the average. */
export function visitCosts(selected: readonly (EconomicStop | ExperiencePackage)[]) {
  const paid = selected.filter(({ price }) => price > 0);
  const cents = paid.reduce((total, stop) => total + Math.round(stop.price * 100), 0);
  const total = cents / 100;
  const averagePaid = paid.length ? cents / paid.length / 100 : 0;
  return { total, average: selected.length ? averagePaid : null };
}
