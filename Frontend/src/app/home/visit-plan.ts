import { computed, signal } from '@angular/core';
import type {
  EconomicStop,
  ExperiencePackage,
  ItineraryDetail,
  PackageChange,
} from '../api/itinerary';
import { withRating } from '../api/experiences';
import type { RatingUpdate } from '../api/ratings';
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
    this.applyCatalog(detail, ids);
    this.packageIds.set(new Set());
    for (const id of packages) this.selectPackage(id, true);
    this.changes.set(changes.filter((change) => this.packageIds().has(change.id)));
  }

  private applyCatalog(detail: ItineraryDetail, ids: readonly string[]): void {
    const available = new Set(detail.variants?.map((variant) => variant.id));
    this.itinerary.set(detail);
    this.selectedVariants.set(new Set(ids.filter((id) => available.has(id))));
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
      if (refreshed === current) return false;
      this.applyCatalog(refreshed, [...this.selectedVariants()]);
      return true;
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

  /** A changed score in a ranked leg requires a fresh server order, including approval-time ties. */
  updateRating(update: RatingUpdate): boolean {
    const detail = this.itinerary();
    if (!detail?.variants) return false;
    const current = detail.variants.find((item) => item.id === update.id);
    if (!current) return false;
    const updated = withRating(current, update);
    if (updated === current) return false;
    this.itinerary.set({
      ...detail,
      variants: detail.variants.map((item) => (item === current ? updated : item)),
    });
    return current.position != null;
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
    const selected = this.selectedVariants();
    if (!checked) {
      const remaining = new Set(selected);
      remaining.delete(id);
      this.selectedVariants.set(remaining);
      return;
    }
    if (this.includedIds().has(id) || selected.has(id)) return;
    const leg = this.legs().find((item) => item.variantsById.has(id));
    if (!leg) return;
    // Insert at the displayed position without reordering choices already on the map.
    const index = leg.variants.findIndex((item) => item.id === id);
    const next = leg.variants.slice(index + 1).find((item) => selected.has(item.id));
    const ids = [...selected];
    ids.splice(next ? ids.indexOf(next.id) : ids.length, 0, id);
    this.selectedVariants.set(new Set(ids));
  }

  private readonly legs = computed(() => routeLegs(this.itinerary()));
  readonly route = computed(() => {
    const selection = [...this.selectedVariants()];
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

  /** A manual move also moves unranked cards. Ranked cards always stay in the published order. */
  moveVariant(selected: readonly EconomicStop[], index: number, direction: -1 | 1): void {
    const variant = selected[index];
    const adjacent = selected[index + direction];
    if (!variant || !adjacent) return;

    const ids = [...this.selectedVariants()];
    const first = ids.indexOf(variant.id);
    const second = ids.indexOf(adjacent.id);
    if (first < 0 || second < 0) return;
    [ids[first], ids[second]] = [ids[second], ids[first]];
    this.selectedVariants.set(new Set(ids));
    if (variant.position != null) return;

    // The catalog and the saved visit may already differ after the editor disabled ranking.
    const reordered = [...selected];
    reordered[index] = adjacent;
    reordered[index + direction] = variant;
    const slots = new Set(selected);
    this.itinerary.update((detail) => {
      if (!detail?.variants) return detail;
      let next = 0;
      const variants = detail.variants.map((item) => (slots.has(item) ? reordered[next++] : item));
      return { ...detail, variants };
    });
  }
}
