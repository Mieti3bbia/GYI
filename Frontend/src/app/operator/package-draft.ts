import { computed, signal } from '@angular/core';
import type {
  EconomicStopProposal,
  ExperiencePackage,
  ItinerarySummary,
  PackageInput,
} from '../api/itinerary';
import { hasCentPrecision } from '../stops/validators';

interface SegmentChoices {
  key: string;
  itineraryId: string;
  open: boolean;
  label: string;
  proposals: EconomicStopProposal[];
}

function segmentKey(itineraryId: string, from: string, to: string) {
  return [itineraryId, from, to].join('/');
}

/** Equal stop names or even the same directed pair on different itineraries must not merge. */
function packageSegments(proposals: EconomicStopProposal[], open: Set<string>): SegmentChoices[] {
  const groups = new Map<string, SegmentChoices>();
  for (const proposal of proposals) {
    const { itineraryId, status, stop, itineraryTitle, departureName, arrivalName } = proposal;
    if (status !== 'approved') continue;
    const key = segmentKey(itineraryId, stop.departureStopId, stop.arrivalStopId);
    if (!groups.has(key)) {
      groups.set(key, {
        key,
        itineraryId,
        open: open.has(itineraryId),
        label: itineraryTitle + ' · ' + departureName + ' → ' + arrivalName,
        proposals: [],
      });
    }
    groups.get(key)!.proposals.push(proposal);
  }
  return [...groups.values()].filter((group) => group.proposals.length >= 2);
}

/** The segment and price constraints apply both to new packages and to edits. */
export class PackageDraft {
  readonly editing = signal<ExperiencePackage | undefined>(undefined);
  readonly selectedKey = signal('');
  readonly name = signal('');
  readonly price = signal<number | null>(null);
  readonly ids = signal<string[]>([]);
  private readonly groups = signal<SegmentChoices[]>([]);
  readonly segments = computed(() => {
    const offer = this.editing();
    return this.groups().filter((group) =>
      offer ? group.itineraryId === offer.itineraryId : group.open,
    );
  });
  readonly segment = computed(() =>
    this.segments().find((item) => item.key === this.selectedKey()),
  );
  readonly totalCents = computed(
    () =>
      this.segment()?.proposals.reduce(
        (sum, { stop }) =>
          this.ids().includes(stop.id) ? sum + Math.round(stop.price * 100) : sum,
        0,
      ) ?? 0,
  );
  readonly maximum = computed(() => Math.max(0, this.totalCents() - 1) / 100);
  readonly validPrice = computed(() => {
    const price = this.price();
    return price !== null && price > 0 && price <= this.maximum() && hasCentPrecision(price);
  });

  readonly input = computed<PackageInput | null>(() => {
    const name = this.name().trim();
    const price = this.price();
    const experienceIds = this.ids();
    if (!name || experienceIds.length < 2 || !this.validPrice() || price === null) return null;
    return { name, price, experienceIds };
  });

  setChoices(
    proposals: EconomicStopProposal[],
    routes: readonly Pick<ItinerarySummary, 'id'>[],
  ): void {
    this.groups.set(packageSegments(proposals, new Set(routes.map((route) => route.id))));
  }

  canEdit(offer: ExperiencePackage): boolean {
    return (
      !this.awaitingDecision(offer) &&
      this.groups().some((group) => group.itineraryId === offer.itineraryId)
    );
  }

  awaitingDecision(offer: ExperiencePackage): boolean {
    return offer.status === 'pending' && offer.revision > 1;
  }

  start(offer?: ExperiencePackage): void {
    this.editing.set(offer);
    this.name.set(offer?.name ?? '');
    this.price.set(offer?.price ?? null);
    const original =
      offer && segmentKey(offer.itineraryId, offer.departureStopId, offer.arrivalStopId);
    const group = this.segments().find((item) => item.key === original) ?? this.segments()[0];
    this.selectedKey.set(group.key);
    this.ids.set(
      offer?.experienceIds.filter((id) => group.proposals.some((p) => p.stop.id === id)) ?? [],
    );
  }

  selectSegment(key: string): void {
    this.selectedKey.set(key);
    this.ids.set([]);
  }

  toggle(id: string, checked: boolean): void {
    this.ids.update((ids) => (checked ? [...ids, id] : ids.filter((other) => other !== id)));
  }
}
