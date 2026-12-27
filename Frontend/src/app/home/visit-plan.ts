import { computed, signal } from '@angular/core';
import type { EconomicStop, ExperiencePackage, ItineraryDetail } from '../api/itinerary';

/** One visit order for the timeline, the map and the cost summary. */
export class VisitPlan {
  readonly itinerary = signal<ItineraryDetail | null>(null);
  private readonly selectedVariants = signal(new Set<string>());
  private readonly packageIds = signal(new Set<string>());
  private readonly missingPackages = signal<{ id?: string; name: string }[]>([]);
  readonly unavailablePackages = computed(() => this.missingPackages().map((item) => item.name));
  readonly selectedPackages = computed(() => {
    const offers = new Map(this.itinerary()?.packages?.map((offer) => [offer.id, offer]));
    return [...this.packageIds()].flatMap((id) => offers.get(id) ?? []);
  });
  readonly includedIds = computed(
    () => new Set(this.selectedPackages().flatMap((offer) => offer.experienceIds)),
  );
  readonly experienceCount = computed(() => this.selectedVariants().size + this.includedIds().size);

  reset(): void {
    this.itinerary.set(null);
    this.selectedVariants.set(new Set());
    this.packageIds.set(new Set());
    this.missingPackages.set([]);
  }

  /** Rebuild the original order using only experiences that are still public. */
  restore(
    detail: ItineraryDetail,
    ids: readonly string[],
    packages: readonly string[] = [],
    unavailable?: readonly string[],
  ): void {
    if (unavailable) this.missingPackages.set(unavailable.map((name) => ({ name })));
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
    this.packageIds.set(new Set());
    for (const id of packages) this.selectPackage(id, true);
  }

  /** An offer is atomic. Losing a member must not turn the others into full-price purchases. */
  refresh(detail: ItineraryDetail): void {
    const current = this.itinerary();
    if (!current || current.id !== detail.id) return;
    const latest = new Map(
      (detail.packages ?? [])
        .filter((offer) => offer.status === 'approved')
        .map((offer) => [offer.id, offer.revision]),
    );
    const changed = (offer: ExperiencePackage) => latest.get(offer.id) !== offer.revision;
    if ((current.packages?.length ?? 0) === latest.size && !current.packages?.some(changed)) return;
    const previous = this.selectedPackages();
    const missing = previous.filter(changed);
    const retain = previous.filter((offer) => !changed(offer));
    this.missingPackages.update((items) => [
      ...items,
      ...missing.map(({ id, name }) => ({ id, name })),
    ]);
    this.restore(
      detail,
      this.economicStops().map((item) => item.id),
      retain.map((offer) => offer.id),
    );
  }

  packageBlocked(offer: ExperiencePackage): boolean {
    return (
      !this.packageIds().has(offer.id) &&
      offer.experienceIds.some(
        (id) => this.selectedVariants().has(id) || this.includedIds().has(id),
      )
    );
  }

  selectPackage(id: string, checked: boolean): void {
    const ids = new Set(this.packageIds());
    if (checked) {
      const offer = this.itinerary()?.packages?.find((item) => item.id === id);
      if (!offer || offer.status !== 'approved' || this.packageBlocked(offer)) return;
      this.missingPackages.update((items) => items.filter((item) => item.id !== id));
      ids.add(id);
    } else ids.delete(id);
    this.packageIds.set(ids);
  }

  select(id: string, checked: boolean): void {
    if (checked && this.includedIds().has(id)) return;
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
      const packages = (detail.packages ?? []).filter(
        (offer) =>
          offer.status === 'approved' &&
          offer.departureStopId === stop.id &&
          offer.arrivalStopId === next?.id,
      );
      return { stop, next, variants, packages };
    });
  });
  readonly route = computed(() => {
    const selection = this.selectedVariants();
    return this.legs().map((leg) => {
      const selected = leg.variants.filter(({ id }) => selection.has(id));
      const chosenPackages = this.selectedPackages().filter((offer) =>
        leg.packages.includes(offer),
      );
      const included = chosenPackages.flatMap((offer) =>
        offer.experienceIds.flatMap(
          (id) => leg.variants.find((variant) => variant.id === id) ?? [],
        ),
      );
      return { ...leg, selected, chosenPackages, included };
    });
  });
  // Interleave selected experiences with fixed stops in the same visit order used by the summary.
  readonly mappedStops = computed(() =>
    this.route().flatMap(({ stop, selected, included }) => [
      stop,
      ...[...included, ...selected].map((variant) => ({ ...variant, optional: true })),
    ]),
  );
  readonly economicStops = computed(() => this.route().flatMap(({ selected }) => selected));
  readonly charges = computed(() => [...this.selectedPackages(), ...this.economicStops()]);
  // Sum integer cents. A package counts as a single paid choice.
  readonly costs = computed(() => {
    const selected = this.charges();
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
