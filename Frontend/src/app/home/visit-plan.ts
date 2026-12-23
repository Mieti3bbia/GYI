import { computed, signal } from '@angular/core';
import type { EconomicStop, ItineraryDetail } from '../api/itinerary';

/** One visit order for the timeline, the map and the cost summary. */
export class VisitPlan {
  readonly itinerary = signal<ItineraryDetail | null>(null);
  private readonly selectedVariants = signal(new Set<string>());
  readonly experienceCount = computed(() => this.selectedVariants().size);

  reset(): void {
    this.itinerary.set(null);
    this.selectedVariants.set(new Set());
  }

  /** Rebuild the original order using only experiences that are still public. */
  restore(detail: ItineraryDetail, ids: readonly string[]): void {
    const available = new Map((detail.variants ?? []).map((variant) => [variant.id, variant]));
    const selected: EconomicStop[] = [];
    for (const id of ids) {
      const variant = available.get(id);
      if (!variant) continue;
      selected.push(variant);
      available.delete(id);
    }
    this.itinerary.set({ ...detail, variants: [...selected, ...available.values()] });
    this.selectedVariants.set(new Set(selected.map((variant) => variant.id)));
  }

  select(id: string, checked: boolean): void {
    const selected = new Set(this.selectedVariants());
    if (checked) selected.add(id);
    else selected.delete(id);
    this.selectedVariants.set(selected);
  }

  // Match both endpoints to place each optional experience on its directed fixed-stop segment.
  private readonly legs = computed(() => {
    const detail = this.itinerary();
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
        variantsByDeparture
          .get(stop.id)
          ?.filter(({ arrivalStopId }) => arrivalStopId === next?.id) ?? [];
      return { stop, next, variants };
    });
  });
  readonly route = computed(() => {
    const selection = this.selectedVariants();
    return this.legs().map((leg) => ({
      ...leg,
      selected: leg.variants.filter(({ id }) => selection.has(id)),
    }));
  });
  // Interleave selected experiences with fixed stops in the same visit order used by the summary.
  readonly mappedStops = computed(() =>
    this.route().flatMap(({ stop, selected }) => [
      stop,
      ...selected.map((variant) => ({ ...variant, optional: true })),
    ]),
  );
  readonly economicStops = computed(() => this.route().flatMap(({ selected }) => selected));
  // Sum integer cents and use paid selections as the denominator of the per-experience average.
  readonly costs = computed(() => {
    const selected = this.economicStops();
    const paid = selected.filter(({ price }) => price > 0);
    const cents = paid.reduce((total, stop) => total + Math.round(stop.price * 100), 0);
    const total = cents / 100;
    const averagePaid = paid.length ? cents / paid.length / 100 : 0;
    return { total, average: selected.length ? averagePaid : null };
  });

  /** Changes display order inside the leg's selected experiences using the original variant identities. */
  moveVariant(selected: readonly EconomicStop[], index: number, direction: -1 | 1): void {
    const variant = selected[index];
    const adjacent = selected[index + direction];
    if (!variant || !adjacent) return;

    this.itinerary.update((detail) => {
      if (!detail?.variants) return detail;
      const from = detail.variants.indexOf(variant);
      const to = detail.variants.indexOf(adjacent);
      if (from < 0 || to < 0) return detail;

      const variants = [...detail.variants];
      [variants[from], variants[to]] = [variants[to], variants[from]];
      return { ...detail, variants };
    });
  }
}
