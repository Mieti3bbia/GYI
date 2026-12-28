import { computed, signal } from '@angular/core';
import type {
  EconomicStop,
  ExperiencePackage,
  ItineraryDetail,
  PackageChange,
} from '../api/itinerary';
import { routeLegs, selectLeg, visitCosts } from './visit-route';

/** One visit order for the timeline, the map and the cost summary. */
export class VisitPlan {
  readonly itinerary = signal<ItineraryDetail | null>(null);
  private readonly selectedVariants = signal(new Set<string>());
  private readonly packageIds = signal(new Set<string>());
  private readonly missingPackages = signal<{ id?: string; name: string }[]>([]);
  readonly unavailablePackages = computed(() => this.missingPackages().map((item) => item.name));
  private readonly changes = signal<readonly PackageChange[]>([]);
  readonly modifiedPackages = computed(
    () => new Map(this.changes().map((change) => [change.id, change])),
  );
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
    this.changes.set([]);
  }

  /** Rebuild the original order using only experiences that are still public. */
  restore(
    detail: ItineraryDetail,
    ids: readonly string[],
    packages: readonly string[] = [],
    unavailable?: readonly string[],
    changes: readonly PackageChange[] = [],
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
    this.changes.set(changes.filter((change) => this.packageIds().has(change.id)));
  }

  /** An offer is atomic. Losing a member must not turn the others into full-price purchases. */
  refresh(detail: ItineraryDetail): void {
    const current = this.itinerary();
    if (!current || current.id !== detail.id) return;
    const latest = new Map(
      (detail.packages ?? [])
        .filter((offer) => offer.status === 'approved')
        .map((offer) => [offer.id, offer]),
    );
    const changed = (offer: ExperiencePackage) => latest.get(offer.id)?.revision !== offer.revision;
    if ((current.packages?.length ?? 0) === latest.size && !current.packages?.some(changed)) return;

    const previous = this.selectedPackages();
    const retained = new Set<string>();
    const included = new Set<string>();
    const changes: PackageChange[] = [];
    const missing = this.missingPackages().filter((item) => !item.id || !latest.has(item.id));
    // As on the server, replacements win conflicts. Preserve the visitor's original price across refreshes.
    for (const offer of [...previous].sort((a, b) => Number(changed(b)) - Number(changed(a)))) {
      const replacement = latest.get(offer.id);
      if (!replacement || replacement.experienceIds.some((id) => included.has(id))) {
        missing.push({ id: offer.id, name: offer.name });
        continue;
      }
      retained.add(offer.id);
      for (const id of replacement.experienceIds) included.add(id);
      const old = this.modifiedPackages().get(offer.id);
      if (old || changed(offer)) {
        changes.push({
          id: offer.id,
          name: replacement.name,
          previousPrice: old?.previousPrice ?? offer.price,
          previousRevision: old?.previousRevision ?? offer.revision,
          newPrice: replacement.price,
          revision: replacement.revision,
        });
      }
    }
    this.missingPackages.set(missing);
    this.restore(
      detail,
      this.economicStops()
        .map((item) => item.id)
        .filter((id) => !included.has(id)),
      previous.map((offer) => offer.id).filter((id) => retained.has(id)),
      undefined,
      changes,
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
    } else {
      ids.delete(id);
      this.changes.update((items) => items.filter((item) => item.id !== id));
    }
    this.packageIds.set(ids);
  }

  select(id: string, checked: boolean): void {
    if (checked && this.includedIds().has(id)) return;
    const selected = new Set(this.selectedVariants());
    if (checked) selected.add(id);
    else selected.delete(id);
    this.selectedVariants.set(selected);
  }

  private readonly legs = computed(() => routeLegs(this.itinerary()));
  readonly route = computed(() => {
    const selection = this.selectedVariants();
    const packages = this.selectedPackages();
    return this.legs().map((leg) => selectLeg(leg, selection, packages));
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
  readonly costs = computed(() => visitCosts(this.charges()));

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
