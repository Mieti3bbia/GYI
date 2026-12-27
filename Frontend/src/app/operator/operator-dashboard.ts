import { NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  Injector,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { OperatorSettings, type OpportunityChoice } from './operator-settings';
import { InboxState } from './inbox-state';
import { finalize, forkJoin } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import {
  EconomicStopProposal,
  EconomicStopProposalHistoryEntry,
  ItineraryNotification,
  proposalStatus,
} from '../api/itinerary';
import { bindRequest } from '../api/request';
import { LogoutButton } from '../auth/logout-button';
import { timestampFormatter, formatPrice, experiencePrice } from '../ui/format';
import { Navbar } from '../ui/navbar';
import { ProposalColumnHeader, ProposalTable } from '../ui/proposal-table';
import { DialogClose } from '../ui/dialog-close';
import { UiIcon } from '../ui/ui-icon';
import { InboxDialog } from './inbox';
import { ProposalComposer, type ProposalEdit } from './proposal-composer';
import { ExperienceTiming } from '../stops/experience-timing';
import { OperatorPackages } from './operator-packages';

type Workspace = 'compose' | 'proposals' | 'packages';

/** Manages the operator's opportunities, experience proposals, geographic preview, and inbox. */
@Component({
  providers: [InboxState],
  imports: [
    DialogClose,
    ExperienceTiming,
    LogoutButton,
    InboxDialog,
    ProposalComposer,
    NgTemplateOutlet,
    OperatorSettings,
    OperatorPackages,
    Navbar,
    UiIcon,
    ProposalColumnHeader,
  ],
  templateUrl: './operator-dashboard.html',
  styleUrls: ['./operator-dashboard.css', './operator-proposals.css', './proposal-list.css'],
})
export class OperatorDashboard {
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly composer = viewChild.required(ProposalComposer);
  private readonly proposalsHeading =
    viewChild.required<ElementRef<HTMLElement>>('proposalsHeading');
  protected readonly itineraries = signal<{ id: string; title: string }[]>([]);
  protected readonly proposals = signal<EconomicStopProposal[]>([]);
  protected readonly workspaceView = signal<Workspace>('proposals');
  protected readonly table = new ProposalTable(this.proposals, 'itinerary');
  protected readonly statusOptions = Object.entries(proposalStatus);
  protected readonly editing = signal<ProposalEdit | null>(null);
  private readonly resubmissionsAwaitingRejection = computed(() => {
    const sources = new Set<string>();
    for (const { status, resubmittedFromId } of this.proposals()) {
      if (resubmittedFromId && status !== 'rejected') sources.add(resubmittedFromId);
    }
    return sources;
  });
  protected readonly loading = signal(false);
  protected readonly saving = signal(false);
  protected readonly loadError = signal(false);
  protected readonly withdrawal = signal<EconomicStopProposal | null>(null);
  protected readonly withdrawalError = signal<string | null>(null);
  protected readonly withdrawalNotice = signal<string | null>(null);
  protected readonly history = signal<{
    title: string;
    entries: EconomicStopProposalHistoryEntry[] | null;
    failed: boolean;
  } | null>(null);
  protected readonly status = proposalStatus;
  protected readonly formatPrice = formatPrice;
  protected readonly experiencePrice = experiencePrice;
  protected readonly formatTimestamp = timestampFormatter('medium');
  private readonly performWrite = bindRequest(this.saving);

  constructor() {
    this.refresh();
  }

  protected startCopy(proposal: EconomicStopProposal): void {
    if (this.loading() || this.saving() || this.editing()) return;
    this.composer().startEditing(proposal, 'copy');
    this.showWorkspace('compose');
  }

  protected refresh(preferredItinerary?: string, onLoaded?: (success: boolean) => void): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.loadError.set(false);
    forkJoin({ itineraries: this.api.openItineraries(), proposals: this.api.operatorProposals() })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: ({ itineraries, proposals }) => {
          this.itineraries.set(itineraries);
          this.proposals.set(proposals);
          if (onLoaded) {
            onLoaded(true);
            return;
          }
          if (this.editing()) return;
          const selected = preferredItinerary ?? this.composer().itineraryId();
          if (selected)
            this.composer().selectItinerary(
              itineraries.some(({ id }) => id === selected) ? selected : '',
            );
        },
        error: () => {
          this.loadError.set(true);
          onLoaded?.(false);
        },
      });
  }

  protected openOpportunity(choice: OpportunityChoice, settings: OperatorSettings): void {
    if (this.loading() || this.saving() || this.editing()) return;
    settings.error.set(null);
    this.refresh(undefined, (loaded) => {
      if (!settings.open) return;
      if (!loaded || !this.itineraries().some((i) => i.id === choice.id)) {
        settings.error.set(
          loaded
            ? 'Questo itinerario non accetta più proposte.'
            : 'Impossibile aggiornare gli itinerari.',
        );
        return;
      }
      settings.close();
      this.showWorkspace('compose');
      this.composer().selectItinerary(choice.id, choice.segment);
    });
  }

  protected openNotification(notification: ItineraryNotification, dialog: InboxDialog): void {
    if (!notification.open || this.loading() || this.editing()) return;
    dialog.close();
    this.showWorkspace('compose');
    this.refresh(notification.itineraryId);
  }

  protected openNotifiedProposal(
    notification: ItineraryNotification,
    inboxDialog: InboxDialog,
    historyDialog: HTMLDialogElement,
  ): void {
    if (!notification.proposalId) return;
    inboxDialog.close();
    this.showHistory(notification.proposalId, notification.proposalName ?? '', historyDialog);
  }

  /** Loads current proposal and participation data before acting on an earlier rejection. */
  protected resubmitFromNotification(
    notification: ItineraryNotification,
    inboxDialog: InboxDialog,
  ): void {
    if (
      notification.outcome !== 'rejected' ||
      !notification.proposalId ||
      this.loading() ||
      this.saving() ||
      this.editing()
    )
      return;

    inboxDialog.error.set(null);
    this.refresh(undefined, (loaded) => {
      if (!inboxDialog.open) return;
      if (!loaded) {
        inboxDialog.error.set('Impossibile aggiornare la proposta.');
        return;
      }

      const proposal = this.proposals().find(({ stop }) => stop.id === notification.proposalId);
      if (proposal?.status !== 'rejected') {
        inboxDialog.error.set('Puoi riproporre solo una proposta rifiutata ancora disponibile.');
        return;
      }
      const blocked = this.resubmissionBlock(proposal);
      if (blocked) {
        inboxDialog.error.set(blocked);
        return;
      }
      inboxDialog.close();
      this.startEditing(proposal);
    });
  }

  protected canEdit(proposal: EconomicStopProposal): boolean {
    return proposal.status === 'pending' || proposal.status === 'approved';
  }

  /** Uses the current list for immediate feedback while the API rechecks eligibility on submission. */
  protected resubmissionBlock(proposal: EconomicStopProposal): string | null {
    if (!this.itineraries().some(({ id }) => id === proposal.itineraryId)) {
      return 'L’itinerario non accetta più nuove proposte.';
    }
    if (this.resubmissionsAwaitingRejection().has(proposal.stop.id)) {
      return 'Puoi riproporla quando il nuovo invio viene rifiutato.';
    }
    return null;
  }

  protected originalProposal(proposal: EconomicStopProposal): EconomicStopProposal | undefined {
    const originalId = proposal.resubmittedFromId;
    return originalId ? this.proposals().find(({ stop }) => stop.id === originalId) : undefined;
  }

  protected editProposal(proposal: EconomicStopProposal): void {
    if (this.saving() || this.loading() || this.editing()) return;
    if (proposal.status === 'rejected') {
      if (this.resubmissionBlock(proposal)) return;
    } else if (!this.canEdit(proposal)) {
      return;
    }
    this.startEditing(proposal);
  }

  private startEditing(proposal: EconomicStopProposal): void {
    this.composer().startEditing(proposal, proposal.status === 'rejected' ? 'resubmit' : 'edit');
    this.showWorkspace('compose');
  }

  protected newExperience(): void {
    if (this.editing()) this.composer().cancelEdit();
    this.showWorkspace('compose');
  }

  protected showWorkspace(view: Workspace): void {
    if (view !== 'compose' && this.editing()) this.composer().cancelEdit();
    this.workspaceView.set(view);
    afterNextRender(
      () => {
        if (this.workspaceView() !== view) return;
        if (view === 'compose') this.composer().focus();
        else if (view === 'proposals') this.proposalsHeading().nativeElement.focus();
      },
      { injector: this.injector },
    );
  }

  protected canWithdraw(proposal: EconomicStopProposal): boolean {
    return proposal.status !== 'withdrawn' && proposal.status !== 'removed';
  }

  protected showWithdrawal(proposal: EconomicStopProposal, dialog: HTMLDialogElement): void {
    if (this.saving() || this.loading() || !this.canWithdraw(proposal)) return;
    this.withdrawalError.set(null);
    this.withdrawal.set(proposal);
    dialog.showModal();
  }

  protected withdraw(dialog: HTMLDialogElement): void {
    const proposal = this.withdrawal();
    if (!proposal || !this.canWithdraw(proposal) || this.saving() || this.loading()) return;
    this.withdrawalError.set(null);
    this.withdrawalNotice.set(null);
    this.performWrite(this.api.withdrawProposal(proposal.stop.id), {
      next: () => {
        if (this.editing()?.stop.id === proposal.stop.id) this.composer().cancelEdit();
        this.withdrawalNotice.set(`«${proposal.stop.name}» ritirata.`);
        dialog.close();
        this.refresh();
      },
      error: (error) =>
        this.withdrawalError.set(error.error?.detail ?? 'Impossibile ritirare la proposta.'),
    });
  }

  protected showHistory(proposalId: string, title: string, dialog: HTMLDialogElement): void {
    const current = { title, entries: null, failed: false };
    this.history.set(current);
    dialog.showModal();
    this.api
      .operatorProposalHistory(proposalId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (entries) => {
          if (this.history() === current) this.history.set({ ...current, entries });
        },
        error: () => {
          if (this.history() === current) this.history.set({ ...current, failed: true });
        },
      });
  }
}
