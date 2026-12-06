import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  linkedSignal,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { finalize, type Observable } from 'rxjs';
import { EconomicStopProposal, ItinerariesApi, proposalStatus } from '../api/itineraries-api';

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

  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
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
  protected readonly error = signal<string | null>(null);
  protected readonly removalTarget = signal<EconomicStopProposal | null>(null);
  protected readonly removalNotice = signal('');
  protected readonly status = proposalStatus;
  protected readonly euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });

  protected load(): void {
    if (this.working() || this.busy()) return;
    this.error.set(null);
    this.working.set(true);
    this.api
      .itineraryProposals(this.itineraryId())
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.working.set(false)),
      )
      .subscribe({
        next: (proposals) => this.proposals.set(proposals),
        error: () => this.error.set('Impossibile caricare le proposte.'),
      });
  }

  protected decide(proposal: EconomicStopProposal, approve: boolean): void {
    if (this.working() || this.busy() || proposal.status !== 'pending' || (approve && !this.open()))
      return;
    this.saveStatus(
      proposal.stop.id,
      approve ? 'approved' : 'rejected',
      this.api.reviewProposal(this.itineraryId(), proposal.stop.id, approve),
      'Impossibile registrare la decisione.',
    );
  }

  protected requestRemoval(proposal: EconomicStopProposal, dialog: HTMLDialogElement): void {
    if (this.working() || this.busy() || proposal.status !== 'approved') return;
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
    if (!proposal || this.working() || this.busy()) return;
    this.saveStatus(
      proposal.stop.id,
      'removed',
      this.api.removeProposal(this.itineraryId(), proposal.stop.id),
      'Impossibile rimuovere la tappa economica.',
      () => {
        this.removalNotice.set(`«${proposal.stop.name}» rimossa dalle varianti.`);
        dialog.close();
      },
    );
  }

  private saveStatus(
    proposalId: string,
    status: EconomicStopProposal['status'],
    request: Observable<void>,
    fallbackError: string,
    saved?: () => void,
  ): void {
    this.error.set(null);
    this.working.set(true);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.working.set(false)),
      )
      .subscribe({
        next: () => {
          this.proposals.update((items) =>
            items.map((item) => (item.stop.id === proposalId ? { ...item, status } : item)),
          );
          saved?.();
        },
        error: (error: HttpErrorResponse) => this.error.set(error.error?.detail ?? fallbackError),
      });
  }
}
