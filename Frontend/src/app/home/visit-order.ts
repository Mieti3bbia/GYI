import { withRating } from '../api/experiences';
import type { EconomicStop, ItineraryDetail } from '../api/itinerary';

/** Insert before the next selected card on this leg, preserving the visitor's earlier moves. */
export function insertInVisitOrder(
  selected: ReadonlySet<string>,
  variants: readonly EconomicStop[],
  id: string,
): Set<string> {
  const index = variants.findIndex((item) => item.id === id);
  const next = variants.find((item, i) => i > index && selected.has(item.id));
  const ids = [...selected];
  ids.splice(next ? ids.indexOf(next.id) : ids.length, 0, id);
  return new Set(ids);
}

/** A manual move changes the visit order. Ranked cards stay in the published order. */
export function moveInVisitOrder(
  selected: ReadonlySet<string>,
  leg: readonly EconomicStop[],
  index: number,
  direction: -1 | 1,
) {
  const variant = leg[index];
  const adjacent = leg[index + direction];
  if (!variant || !adjacent) return null;

  const ids = [...selected];
  const first = ids.indexOf(variant.id);
  const second = ids.indexOf(adjacent.id);
  if (first < 0 || second < 0) return null;
  [ids[first], ids[second]] = [ids[second], ids[first]];

  const order = new Set(ids);
  if (variant.position != null) return { order };

  // After ranking is disabled the catalog may already differ from the visit. Refill just
  // the selected slots of this leg, leaving all unselected and unrelated cards in place.
  const cards = [...leg];
  cards[index] = adjacent;
  cards[index + direction] = variant;
  return { order, cards };
}

export function reorderCards(
  detail: ItineraryDetail,
  cards: readonly EconomicStop[],
): ItineraryDetail {
  if (!detail.variants) return detail;
  const slots = new Set(cards);
  let next = 0;
  const variants = detail.variants.map((item) => (slots.has(item) ? cards[next++] : item));
  return { ...detail, variants };
}

/** Keep local card order on a ratings or deadline refresh. A changed ranking replaces it. */
export function refreshVariants(
  current: ItineraryDetail,
  incoming: ItineraryDetail,
): ItineraryDetail {
  const previous = current.variants ?? [];
  const incomingById = new Map((incoming.variants ?? []).map((item) => [item.id, item]));
  const rankingChanged = incoming.segments?.some(
    (leg, index) => leg.rankingEnabled !== current.segments?.[index]?.rankingEnabled,
  );
  if (rankingChanged || previous.length !== incomingById.size) return incoming;

  const variants: EconomicStop[] = [];
  let changed = false;
  for (const item of previous) {
    const latest = incomingById.get(item.id);
    if (!latest || latest.position !== item.position) return incoming;

    const rated = withRating(item, latest);
    const hours = latest.cancellationDeadlineHours;
    const updated =
      (hours ?? null) === (item.cancellationDeadlineHours ?? null)
        ? rated
        : { ...rated, cancellationDeadlineHours: hours };
    if (updated !== item) changed = true;
    variants.push(updated);
  }
  return changed ? { ...current, variants, packages: incoming.packages } : current;
}
