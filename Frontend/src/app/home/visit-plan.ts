import { computed, signal } from '@angular/core';
import type {
  EconomicStop,
  ExperiencePackage,
  ItineraryDetail,
  PackageChange,
} from '../api/itinerary';
import type { RatingUpdate } from '../api/ratings-api';
import { originalRevisions, reconcilePackages, type MissingPackage } from './visit-packages';
import {
  refreshVariants,
  routeLegs,
  sameSelection,
  selectLeg,
  visitCosts,
  type ShareSelection,
} from './visit-route';

/** One visit order for the timeline, the map and the cost summary. */
export class VisitPlan {
  readonly itinerary = signal<ItineraryDetail | null>(null);
  private readonly selectedVariants = signal(new Set<string>());
  private readonly packageIds = signal(new Set<string>());
  private readonly missingPackages = signal<MissingPackage[]>([]);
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
  refresh(detail: ItineraryDetail): boolean {
    const current = this.itinerary();
    if (!current || current.id !== detail.id) return false;
    const update = reconcilePackages(current.packages ?? [], detail.packages ?? [], {
      selected: this.selectedPackages(),
      unavailable: this.missingPackages(),
      modifications: this.modifiedPackages(),
    });
    if (!update) {
      const refreshed = refreshVariants(current, detail);
      this.itinerary.set(refreshed);
      return refreshed !== current;
    }

    this.missingPackages.set(update.missing);
    const singles = this.economicStops()
      .map((item) => item.id)
      .filter((id) => !update.included.has(id));
    this.restore(detail, singles, update.packageIds, undefined, update.changes);
    return true;
  }

  packageSelected(id: string): boolean {
    return this.packageIds().has(id);
  }

  updateRating({ id, averageScore, ratingCount }: RatingUpdate): void {
    const detail = this.itinerary();
    const current = detail?.variants?.find((item) => item.id === id);
    if (
      !detail?.variants ||
      !current ||
      (current.averageScore === averageScore && current.ratingCount === ratingCount)
    )
      return;
    this.itinerary.set({
      ...detail,
      variants: detail.variants.map((item) =>
        item === current ? { ...item, averageScore, ratingCount } : item,
      ),
    });
  }

  packageBlocked(offer: ExperiencePackage): boolean {
    return (
      !this.packageSelected(offer.id) &&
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
    this.route().flatMap(({ stop, selected, chosenPackages }) => [
      stop,
      ...[...chosenPackages.flatMap(({ members }) => members), ...selected].map((variant) => ({
        ...variant,
        optional: true,
      })),
    ]),
  );
  readonly economicStops = computed(() => this.route().flatMap(({ selected }) => selected));
  readonly shareSelection = computed<ShareSelection>(
    () => {
      const packages = this.selectedPackages();
      return {
        experienceIds: this.economicStops().map((item) => item.id),
        packageIds: packages.map((offer) => offer.id),
        currentRevisions: packages.map((offer) => offer.revision),
        originalRevisions: originalRevisions(packages, this.modifiedPackages()),
      };
    },
    { equal: sameSelection },
  );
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
