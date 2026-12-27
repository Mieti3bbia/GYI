import type { EconomicStop, ExperiencePackage, ItineraryDetail } from '../api/itinerary';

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
