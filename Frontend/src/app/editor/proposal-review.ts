import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  linkedSignal,
  model,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize, type Observable } from 'rxjs';
import {
  EconomicStop,
  EconomicStopProposal,
  ItinerariesApi,
  proposalStatus,
} from '../api/itineraries-api';

/** Presents an itinerary's moderation queue, associated experiences, and decisions already recorded. */
@Component({
  selector: 'app-proposal-review',
  templateUrl: './proposal-review.html',
  styleUrl: './proposal-review.css',
})
export class ProposalReview {
  readonly itineraryId = input.required<string>();
  readonly open = input.required<boolean>();
  readonly busy = input(false);
  readonly initialProposals = input.required<readonly EconomicStopProposal[]>();
  readonly preview = model<EconomicStop | null>(null);

  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  // Follow the parent itinerary's loaded data and allow the list to refresh after a decision.
  private readonly proposals = linkedSignal(() => this.initialProposals());
  protected readonly groups = computed(() => {
    const proposals = this.proposals();
    return [
      { title: 'Tappe associate', items: proposals.filter(({ status }) => status === 'approved') },
      { title: 'Da valutare', items: proposals.filter(({ status }) => status === 'pending') },
      {
        title: 'Storico',
        items: proposals.filter(({ status }) => status !== 'approved' && status !== 'pending'),
      },
    ].filter(({ items }) => items.length);
  });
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
  protected readonly euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });

  protected togglePreview(stop: EconomicStop): void {
    this.preview.update((current) => (current?.id === stop.id ? null : stop));
  }

  protected load(): void {
    if (this.blocked()) return;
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

  private perform<T>(
    request: Observable<T>,
    observer: { next: (result: T) => void; error: (error: HttpErrorResponse) => void },
  ): void {
    this.error.set(null);
    this.working.set(true);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.working.set(false)),
      )
      .subscribe(observer);
  }
}
