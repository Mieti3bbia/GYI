import { HttpErrorResponse } from '@angular/common/http';
import { CurrencyPipe } from '@angular/common';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { finalize, map } from 'rxjs';
import {
  ItinerariesApi,
  OperatorProposal,
  ProposalHistoryEntry,
  StopDetails,
} from '../api/itineraries-api';
import { DemoSession } from '../auth/demo-session';
import { StopForm } from '../editor/stop-form';

@Component({
  imports: [CurrencyPipe, RouterLink, StopForm],
  templateUrl: './operator-dashboard.html',
  styleUrl: './operator-dashboard.css',
})
export class OperatorDashboard {
  private readonly api = inject(ItinerariesApi);
  private readonly session = inject(DemoSession);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly proposals = signal<OperatorProposal[]>([]);
  protected readonly loading = signal(false);
  protected readonly loadError = signal(false);
  protected readonly creating = signal(false);
  protected readonly selected = signal<OperatorProposal | null>(null);
  protected readonly saving = signal(false);
  protected readonly actionId = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  protected readonly logoutError = signal(false);
  protected readonly openHistoryId = signal<string | null>(null);
  protected readonly histories = signal<Record<string, ProposalHistoryEntry[] | undefined>>({});
  protected readonly historyLoadingId = signal<string | null>(null);
  protected readonly historyErrorId = signal<string | null>(null);

  constructor() {
    this.loadProposals();
  }

  protected loadProposals(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.loadError.set(false);
    this.api
      .myProposals()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (proposals) => this.proposals.set(proposals),
        error: () => this.loadError.set(true),
      });
  }

  protected newProposal(): void {
    this.selected.set(null);
    this.creating.set(true);
    this.error.set(null);
    this.message.set(null);
  }

  protected edit(proposal: OperatorProposal): void {
    if (proposal.status === 'Withdrawn' || this.saving()) return;
    this.selected.set(proposal);
    this.creating.set(false);
    this.error.set(null);
    this.message.set(null);
  }

  protected cancelForm(): void {
    this.selected.set(null);
    this.creating.set(false);
    this.error.set(null);
  }

  protected save(details: StopDetails): void {
    if (this.saving()) return;
    const proposal = this.selected();
    const request = proposal
      ? this.api.updateProposal(proposal.id, details).pipe(map(() => undefined))
      : this.api.createProposal(details).pipe(map(() => undefined));
    this.saving.set(true);
    this.error.set(null);
    this.message.set(null);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: () => {
          this.message.set(
            proposal
              ? 'Modifiche salvate. La proposta è in attesa di approvazione.'
              : 'Esperienza inviata all’editor per l’approvazione.',
          );
          this.cancelForm();
          this.loadProposals();
        },
        error: (response: HttpErrorResponse) => {
          this.error.set(
            response.status === 404
              ? 'Proposta non trovata o non modificabile.'
              : response.status === 409
                ? 'Esiste già un’esperienza con questi dati.'
                : 'Impossibile salvare la proposta.',
          );
        },
      });
  }

  protected withdraw(proposal: OperatorProposal): void {
    if (this.actionId()) return;
    this.actionId.set(proposal.id);
    this.error.set(null);
    this.message.set(null);
    this.api
      .withdrawProposal(proposal.id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.actionId.set(null)),
      )
      .subscribe({
        next: () => {
          this.message.set('Esperienza ritirata.');
          this.loadProposals();
        },
        error: () => this.error.set('Impossibile ritirare la proposta.'),
      });
  }

  protected toggleHistory(proposalId: string): void {
    if (this.openHistoryId() === proposalId) {
      this.openHistoryId.set(null);
      return;
    }
    this.openHistoryId.set(proposalId);
    if (this.histories()[proposalId] || this.historyLoadingId() === proposalId) return;

    this.historyLoadingId.set(proposalId);
    this.historyErrorId.set(null);
    this.api
      .proposalHistory(proposalId)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.historyLoadingId.set(null)),
      )
      .subscribe({
        next: (history) => this.histories.update((all) => ({ ...all, [proposalId]: history })),
        error: () => this.historyErrorId.set(proposalId),
      });
  }

  protected statusLabel(status: OperatorProposal['status']): string {
    switch (status) {
      case 'Proposed':
        return 'In attesa di approvazione';
      case 'Accepted':
        return 'Approvata e pubblicata';
      case 'Withdrawn':
        return 'Ritirata';
    }
  }

  protected actionLabel(action: ProposalHistoryEntry['action']): string {
    switch (action) {
      case 'Created':
        return 'Proposta creata';
      case 'Updated':
        return 'Dati modificati';
      case 'Approved':
        return 'Proposta approvata';
      case 'Withdrawn':
        return 'Proposta ritirata';
    }
  }

  protected statusChange(entry: ProposalHistoryEntry): string {
    return entry.previousStatus
      ? `${this.statusLabel(entry.previousStatus)} → ${this.statusLabel(entry.newStatus)}`
      : this.statusLabel(entry.newStatus);
  }

  protected formatDate(value: string): string {
    return new Intl.DateTimeFormat('it-IT', { dateStyle: 'medium', timeStyle: 'short' }).format(
      new Date(value),
    );
  }

  protected logout(): void {
    this.logoutError.set(false);
    this.session
      .logout()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => void this.router.navigate(['/home']),
        error: () => this.logoutError.set(true),
      });
  }
}
