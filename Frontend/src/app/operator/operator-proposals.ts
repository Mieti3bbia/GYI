import { computed, inject, signal } from '@angular/core';
import { forkJoin } from 'rxjs';
import { EconomicStopsApi } from '../api/economic-stops-api';
import type { EconomicStopProposal, ItinerarySummary } from '../api/itinerary';
import { bindRequest } from '../api/request';

/** Keep status-dependent actions in sync with the same pair of lists used by the composer. */
export class OperatorProposals {
  private readonly api = inject(EconomicStopsApi);
  readonly itineraries = signal<Pick<ItinerarySummary, 'id' | 'title'>[]>([]);
  readonly proposals = signal<EconomicStopProposal[]>([]);
  readonly loading = signal(false);
  readonly loadError = signal(false);
  private readonly load = bindRequest(this.loading);
  private readonly openIds = computed(() => new Set(this.itineraries().map((item) => item.id)));
  private readonly resubmissionsAwaitingRejection = computed(() => {
    const sources = new Set<string>();
    for (const { status, resubmittedFromId } of this.proposals()) {
      if (resubmittedFromId && status !== 'rejected') sources.add(resubmittedFromId);
    }
    return sources;
  });

  refresh(finished: (loaded: boolean) => void): void {
    if (this.loading()) return;
    this.loadError.set(false);
    this.load(
      forkJoin({
        itineraries: this.api.openItineraries(),
        proposals: this.api.operatorProposals(),
      }),
      {
        next: ({ itineraries, proposals }) => {
          this.itineraries.set(itineraries);
          this.proposals.set(proposals);
          finished(true);
        },
        error: () => {
          this.loadError.set(true);
          finished(false);
        },
      },
    );
  }

  isOpen(id: string): boolean {
    return this.openIds().has(id);
  }

  canWithdraw(proposal: EconomicStopProposal): boolean {
    return proposal.status !== 'withdrawn' && proposal.status !== 'removed';
  }

  canEdit(proposal: EconomicStopProposal): boolean {
    return proposal.status === 'pending' || proposal.status === 'approved';
  }

  /** Uses the current list for immediate feedback while the API rechecks eligibility on submission. */
  resubmissionBlock(proposal: EconomicStopProposal): string | null {
    if (!this.isOpen(proposal.itineraryId)) {
      return 'L’itinerario non accetta più nuove proposte.';
    }
    if (this.resubmissionsAwaitingRejection().has(proposal.stop.id)) {
      return 'Puoi riproporla quando il nuovo invio viene rifiutato.';
    }
    return null;
  }

  originalProposal(proposal: EconomicStopProposal): EconomicStopProposal | undefined {
    const originalId = proposal.resubmittedFromId;
    return originalId ? this.proposals().find(({ stop }) => stop.id === originalId) : undefined;
  }
}
