import { NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  Component,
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
import { OperatorProposals } from './operator-proposals';
import { EconomicStopsApi } from '../api/economic-stops-api';
import {
  EconomicStopProposal,
  EconomicStopProposalHistoryEntry,
  ItineraryNotification,
  proposalStatus,
} from '../api/itinerary';
import { bindRequest } from '../api/request';
import { LogoutButton } from '../auth/logout-button';
import { cancellationText, timestampFormatter, formatPrice, experiencePrice } from '../ui/format';
import { Navbar } from '../ui/navbar';
import { ProposalColumnHeader, ProposalTable } from '../ui/proposal-table';
import { DialogClose } from '../ui/dialog-close';
import { UiIcon } from '../ui/ui-icon';
import { InboxDialog } from './inbox';
import { DeadlineDialog } from './deadline-dialog';
import { ProposalComposer, type ProposalEdit } from './proposal-composer';
import { ExperienceTiming } from '../stops/experience-timing';
import { OperatorPackages } from './operator-packages';

type Workspace = 'compose' | 'proposals' | 'packages';

/** Manages the operator's opportunities, experience proposals, geographic preview, and inbox. */
@Component({
  providers: [InboxState],
  imports: [
    DeadlineDialog,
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
  private readonly api = inject(EconomicStopsApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly composer = viewChild.required(ProposalComposer);
  private readonly proposalsHeading =
    viewChild.required<ElementRef<HTMLElement>>('proposalsHeading');
  protected readonly list = new OperatorProposals();
  protected readonly workspaceView = signal<Workspace>('proposals');
  protected readonly table = new ProposalTable(this.list.proposals, 'itinerary');
  protected readonly statusOptions = Object.entries(proposalStatus);
  protected readonly editing = signal<ProposalEdit | null>(null);
  protected readonly saving = signal(false);
  protected readonly withdrawal = signal<EconomicStopProposal | null>(null);
  protected readonly withdrawalError = signal<string | null>(null);
  protected readonly proposalNotice = signal<string | null>(null);
  protected readonly history = signal<{
    title: string;
    entries: EconomicStopProposalHistoryEntry[] | null;
    failed: boolean;
  } | null>(null);
  protected readonly status = proposalStatus;
  protected readonly formatPrice = formatPrice;
  protected readonly experiencePrice = experiencePrice;
  protected readonly cancellationText = cancellationText;
  protected readonly formatTimestamp = timestampFormatter('medium');
  private readonly performWrite = bindRequest(this.saving);

  constructor() {
    this.refresh();
  }

  protected startCopy(proposal: EconomicStopProposal): void {
    if (this.list.loading() || this.saving() || this.editing()) return;
    this.composer().startEditing(proposal, 'copy');
    this.showWorkspace('compose');
  }

  protected refresh(preferredItinerary?: string, onLoaded?: (success: boolean) => void): void {
    this.list.refresh((loaded) => {
      if (onLoaded) {
        onLoaded(loaded);
        return;
      }
      if (!loaded || this.editing()) return;
      const selected = preferredItinerary ?? this.composer().itineraryId();
      if (selected) this.composer().selectItinerary(this.list.isOpen(selected) ? selected : '');
    });
  }

  protected openOpportunity(choice: OpportunityChoice, settings: OperatorSettings): void {
    if (this.list.loading() || this.saving() || this.editing()) return;
    settings.error.set(null);
    this.refresh(undefined, (loaded) => {
      if (!settings.open) return;
      if (!loaded || !this.list.isOpen(choice.id)) {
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
    if (!notification.open || this.list.loading() || this.editing()) return;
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
      this.list.loading() ||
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

      const proposal = this.list
        .proposals()
        .find(({ stop }) => stop.id === notification.proposalId);
      if (proposal?.status !== 'rejected') {
        inboxDialog.error.set('Puoi riproporre solo una proposta rifiutata ancora disponibile.');
        return;
      }
      const blocked = this.list.resubmissionBlock(proposal);
      if (blocked) {
        inboxDialog.error.set(blocked);
        return;
      }
      inboxDialog.close();
      this.startEditing(proposal);
    });
  }

  protected editProposal(proposal: EconomicStopProposal): void {
    if (this.saving() || this.list.loading() || this.editing()) return;
    if (proposal.status === 'rejected') {
      if (this.list.resubmissionBlock(proposal)) return;
    } else if (!this.list.canEdit(proposal)) {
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

  protected deadlineSaved(name: string): void {
    this.proposalNotice.set(`Termine di cancellazione aggiornato per «${name}».`);
    this.refresh();
  }

  protected showWithdrawal(proposal: EconomicStopProposal, dialog: HTMLDialogElement): void {
    if (this.saving() || this.list.loading() || !this.list.canWithdraw(proposal)) return;
    this.withdrawalError.set(null);
    this.withdrawal.set(proposal);
    dialog.showModal();
  }

  protected withdraw(dialog: HTMLDialogElement): void {
    const proposal = this.withdrawal();
    if (!proposal || !this.list.canWithdraw(proposal) || this.saving() || this.list.loading())
      return;
    this.withdrawalError.set(null);
    this.proposalNotice.set(null);
    this.performWrite(this.api.withdrawProposal(proposal.stop.id), {
      next: () => {
        if (this.editing()?.stop.id === proposal.stop.id) this.composer().cancelEdit();
        this.proposalNotice.set(`«${proposal.stop.name}» ritirata.`);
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
