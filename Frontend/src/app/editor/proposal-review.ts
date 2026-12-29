import {
  Component,
  computed,
  inject,
  input,
  linkedSignal,
  model,
  output,
  signal,
} from '@angular/core';
import type { Observable } from 'rxjs';
import { EconomicStopsApi } from '../api/economic-stops-api';
import { EconomicStop, EconomicStopProposal, proposalStatus, withRating } from '../api/experiences';
import type { RatingUpdate } from '../api/ratings';
import { bindRequest } from '../api/request';
import { RatingTrigger } from '../ratings/rating-trigger';
import { RatingsDialog } from '../ratings/ratings-dialog';
import { formatPrice, timestampFormatter } from '../ui/format';
import { ProposalColumnHeader, ProposalTable } from '../ui/proposal-table';
import { ExperienceTiming } from '../stops/experience-timing';

/** Presents an itinerary's moderation queue, associated experiences, and decisions already recorded. */
@Component({
  selector: 'app-proposal-review',
  imports: [ExperienceTiming, ProposalColumnHeader, RatingTrigger, RatingsDialog],
  templateUrl: './proposal-review.html',
  styleUrl: './proposal-review.css',
})
export class ProposalReview {
  readonly itineraryId = input.required<string>();
  readonly open = input.required<boolean>();
  readonly readOnly = input(false);
  readonly busy = input(false);
  readonly initialProposals = input.required<readonly EconomicStopProposal[]>();
  readonly preview = model<EconomicStop | null>(null);
  readonly mapRequested = output<void>();
  readonly removed = output<string>();

  private readonly api = inject(EconomicStopsApi);
  // Follow the parent itinerary's loaded data and allow the list to refresh after a decision.
  private readonly proposals = linkedSignal(() => this.initialProposals());
  protected readonly table = new ProposalTable(this.proposals, 'operator');
  protected readonly hasPending = computed(() =>
    this.proposals().some(({ status }) => status === 'pending'),
  );
  protected readonly working = signal(false);
  protected readonly blocked = computed(() => this.working() || this.busy());
  protected readonly error = signal<string | null>(null);
  protected readonly removalTarget = signal<EconomicStopProposal | null>(null);
  protected readonly removalNotice = signal('');
  protected readonly rejectionTarget = signal<EconomicStopProposal | null>(null);
  protected readonly rejectionReason = signal('');
  protected readonly status = proposalStatus;
  private readonly perform = bindRequest(this.working);
  protected readonly formatPrice = formatPrice;
  protected readonly formatTimestamp = timestampFormatter('short');

  protected togglePreview(stop: EconomicStop): void {
    this.preview.update((current) => (current?.id === stop.id ? null : stop));
    if (this.preview()) this.mapRequested.emit();
  }

  protected updateRating(update: RatingUpdate): void {
    this.proposals.update((items) =>
      items.map((item) => {
        if (item.stop.id !== update.id) return item;
        const stop = withRating(item.stop, update);
        return stop === item.stop ? item : { ...item, stop };
      }),
    );
  }

  protected load(): void {
    if (this.blocked()) return;
    this.error.set(null);
    this.perform(this.api.itineraryProposals(this.itineraryId()), {
      next: (proposals) => {
        this.proposals.set(proposals);
        const selected = this.preview();
        if (selected) {
          this.preview.set(proposals.find(({ stop }) => stop.id === selected.id)?.stop ?? null);
        }
      },
      error: () => this.error.set('Impossibile caricare le proposte.'),
    });
  }

  protected approve(proposal: EconomicStopProposal): void {
    if (this.blocked() || proposal.status !== 'pending' || !this.open()) return;
    this.saveStatus(
      proposal.stop.id,
      { status: 'approved' },
      this.api.reviewProposal(this.itineraryId(), proposal.stop.id, {
        approve: true,
        revision: proposal.revision,
      }),
      'Impossibile registrare la decisione.',
    );
  }

  protected requestRejection(proposal: EconomicStopProposal, dialog: HTMLDialogElement): void {
    if (this.blocked() || proposal.status !== 'pending') return;
    this.error.set(null);
    this.rejectionReason.set('');
    this.rejectionTarget.set(proposal);
    dialog.showModal();
  }

  protected resetRejection(): void {
    this.rejectionTarget.set(null);
    this.error.set(null);
  }

  protected reject(dialog: HTMLDialogElement): void {
    const proposal = this.rejectionTarget();
    const reason = this.rejectionReason().trim();
    if (!proposal || !reason || this.blocked()) return;
    this.saveStatus(
      proposal.stop.id,
      { status: 'rejected', rejectionReason: reason },
      this.api.reviewProposal(this.itineraryId(), proposal.stop.id, {
        approve: false,
        reason,
        revision: proposal.revision,
      }),
      'Impossibile rifiutare la proposta.',
      () => dialog.close(),
    );
  }

  protected requestRemoval(proposal: EconomicStopProposal, dialog: HTMLDialogElement): void {
    if (this.blocked() || proposal.status !== 'approved') return;
    this.error.set(null);
    this.removalNotice.set('');
    this.removalTarget.set(proposal);
    dialog.showModal();
  }

  protected resetRemoval(): void {
    this.removalTarget.set(null);
    this.error.set(null);
  }

  protected remove(dialog: HTMLDialogElement): void {
    const proposal = this.removalTarget();
    if (!proposal || this.blocked()) return;
    this.saveStatus(
      proposal.stop.id,
      { status: 'removed' },
      this.api.removeProposal(this.itineraryId(), proposal.stop.id),
      'Impossibile rimuovere la tappa economica.',
      () => {
        this.removalNotice.set(`«${proposal.stop.name}» rimossa dalle varianti.`);
        dialog.close();
        this.removed.emit(proposal.stop.id);
      },
    );
  }

  /** Moves an item to its updated group after the store confirms the moderation write. */
  private saveStatus(
    proposalId: string,
    changes: Pick<EconomicStopProposal, 'status' | 'rejectionReason'>,
    request: Observable<void>,
    fallbackError: string,
    saved?: () => void,
  ): void {
    this.error.set(null);
    this.perform(request, {
      next: () => {
        this.proposals.update((items) =>
          items.map((item) => (item.stop.id === proposalId ? { ...item, ...changes } : item)),
        );
        saved?.();
      },
      error: (error) => this.error.set(error.error?.detail ?? fallbackError),
    });
  }
}
