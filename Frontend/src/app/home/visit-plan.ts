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
import { insertInVisitOrder, moveInVisitOrder, refreshVariants, reorderCards } from './visit-order';
import {
  routeLegs,
  sameSelection,
  selectLeg,
  stopsForMap,
  visitCosts,
  type ShareSelection,
} from './visit-route';

/** One visit order for the timeline, the map and the cost summary. */
export class VisitPlan {
  readonly itinerary = signal<ItineraryDetail | null>(null);
  private readonly selectedIds = signal(new Set<string>());
  private readonly packageIds = signal(new Set<string>());
  private readonly missingPackages = signal<MissingPackage[]>([]);
  readonly unavailablePackages = computed(() => this.missingPackages().map((item) => item.name));
  private readonly changes = signal<readonly PackageChange[]>([]);
  readonly modifiedPackages = computed(
    () => new Map(this.changes().map((change) => [change.id, change])),
  );
  private readonly offersById = computed(
    () => new Map(this.itinerary()?.packages?.map((offer) => [offer.id, offer])),
  );
  readonly selectedPackages = computed(() =>
    [...this.packageIds()].flatMap((id) => this.offersById().get(id) ?? []),
  );
  readonly includedIds = computed(
    () => new Set(this.selectedPackages().flatMap((offer) => offer.experienceIds)),
  );
  readonly experienceCount = computed(() => this.selectedIds().size + this.includedIds().size);

  reset(): void {
    this.itinerary.set(null);
    this.selectedIds.set(new Set());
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
    this.selectedIds.set(new Set(ids.filter((id) => available.has(id))));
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
      this.applyCatalog(refreshed, [...this.selectedIds()]);
      return true;
    }

    this.missingPackages.set(update.missing);
    const singles = this.economicStops()
      .map((item) => item.id)
      .filter((id) => !update.included.has(id));
    this.restore(detail, singles, update.packageIds, undefined, update.changes);
    return true;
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

  packageSelected(id: string): boolean {
    return this.packageIds().has(id);
  }

  packageBlocked(offer: ExperiencePackage): boolean {
    return (
      !this.packageSelected(offer.id) &&
      offer.experienceIds.some((id) => this.selectedIds().has(id) || this.includedIds().has(id))
    );
  }

  selectPackage(id: string, checked: boolean): void {
    const ids = new Set(this.packageIds());
    if (checked) {
      const offer = this.offersById().get(id);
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
    const selected = this.selectedIds();
    if (!checked) {
      const remaining = new Set(selected);
      remaining.delete(id);
      this.selectedIds.set(remaining);
      return;
    }
    if (this.includedIds().has(id) || selected.has(id)) return;
    const leg = this.legs().find((item) => item.variantsById.has(id));
    if (leg) this.selectedIds.set(insertInVisitOrder(selected, leg.variants, id));
  }

  private readonly legs = computed(() => routeLegs(this.itinerary()));
  readonly route = computed(() => {
    const selection = [...this.selectedIds()];
    const packages = this.selectedPackages();
    return this.legs().map((leg) => selectLeg(leg, selection, packages));
  });

  readonly mappedStops = computed(() => this.route().flatMap(stopsForMap));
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

  moveVariant(selected: readonly EconomicStop[], index: number, direction: -1 | 1): void {
    const move = moveInVisitOrder(this.selectedIds(), selected, index, direction);
    if (!move) return;
    this.selectedIds.set(move.order);
    const detail = this.itinerary();
    if (detail && move.cards) this.itinerary.set(reorderCards(detail, move.cards));
  }
}
