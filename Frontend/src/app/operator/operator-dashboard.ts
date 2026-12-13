import { HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { afterNextRender, Component, computed, DestroyRef, inject, Injector, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { catchError, finalize, forkJoin, interval, Observable, of, Subject, switchMap } from 'rxjs';
import {
  EconomicStopInput,
  EconomicStopProposal,
  EconomicStopProposalHistoryEntry,
  ItinerariesApi,
  ItineraryDetail,
  ItineraryNotification,
  OperatorInbox,
  proposalStatus,
} from '../api/itineraries-api';
import { DemoSession } from '../auth/demo-session';
import { RouteMap, type MapCoordinates } from '../map/route-map';
import { Navbar } from '../ui/navbar';
import { type ProposalColumn, ProposalColumnHeader, ProposalSort } from '../ui/proposal-table';
import { UiIcon } from '../ui/ui-icon';

const requiredText = [Validators.required, Validators.pattern(/\S/)];

function amount(control: AbstractControl<number | null>) {
  const price = control.value;
  return price !== null && Number.isFinite(price) && Number(price.toFixed(2)) === price
    ? null
    : { amount: true };
}

/** Manages the operator's opportunities, experience proposals, geographic preview, and inbox. */
@Component({
  imports: [ReactiveFormsModule, NgTemplateOutlet, RouteMap, RouterLink, Navbar, UiIcon, ProposalColumnHeader],
  templateUrl: './operator-dashboard.html',
  styleUrls: ['./operator-dashboard.css', './operator-proposals.css'],
})
export class OperatorDashboard {
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  private readonly router = inject(Router);
  private readonly session = inject(DemoSession);
  private readonly detailRequests = new Subject<string>();
  private readonly builder = inject(FormBuilder);

  protected readonly form = this.builder.group({
    name: this.builder.nonNullable.control('', requiredText),
    description: this.builder.nonNullable.control('', requiredText),
    latitude: this.builder.control<number | null>(null, [
      Validators.required,
      Validators.min(-90),
      Validators.max(90),
    ]),
    longitude: this.builder.control<number | null>(null, [
      Validators.required,
      Validators.min(-180),
      Validators.max(180),
    ]),
    price: this.builder.control<number | null>(null, [
      amount,
      Validators.min(0),
      Validators.max(9999999.99),
    ]),
  });
  // Only name and coordinate changes affect the experience marker.
  private readonly formPosition = toSignal(this.form.valueChanges, {
    initialValue: this.form.value,
    equal: (previous, current) =>
      previous.name === current.name &&
      previous.latitude === current.latitude &&
      previous.longitude === current.longitude,
  });
  protected readonly itineraries = signal<{ id: string; title: string }[]>([]);
  protected readonly proposals = signal<EconomicStopProposal[]>([]);
  protected readonly workspaceView = signal<'compose' | 'proposals'>('compose');
  protected readonly proposalFilter = signal('');
  protected readonly statusOptions = Object.entries(proposalStatus);
  protected readonly proposalSort = new ProposalSort();
  protected readonly proposalColumns: ProposalColumn[] = ['experience', 'itinerary', 'segment', 'status', 'price', 'updated'];
  protected readonly visibleProposals = computed(() => {
    const filter = this.proposalFilter();
    return this.proposalSort.order(this.proposals().filter(({ status }) => !filter || status === filter));
  });
  protected readonly itineraryId = signal('');
  protected readonly detail = signal<ItineraryDetail | null>(null);
  protected readonly segmentOrder = signal('');
  protected readonly editing = signal<EconomicStopProposal | null>(null);
  protected readonly resubmitting = computed(() => this.editing()?.status === 'rejected');
  private readonly resubmissionsAwaitingRejection = computed(() => {
    const sources = new Set<string>();
    for (const { status, resubmittedFromId } of this.proposals()) {
      if (resubmittedFromId && status !== 'rejected') sources.add(resubmittedFromId);
    }
    return sources;
  });
  protected readonly segments = computed(() => {
    const detail = this.detail();
    const editing = this.editing();
    if (detail && (detail.acceptsEconomicStops || (editing && !this.resubmitting()))) {
      const names = new Map(detail.stops.map(({ id, name }) => [id, name]));
      return detail.segments.map((segment) => {
        const departureName = names.get(segment.departureStopId) ?? 'Partenza';
        const arrivalName = names.get(segment.arrivalStopId) ?? 'Arrivo';
        return { ...segment, departureName, arrivalName };
      });
    }

    if (!editing || this.resubmitting()) return [];
    // Use the recorded segment when an existing proposal's public route is unavailable.
    const { stop, departureName, arrivalName } = editing;
    return [
      {
        order: 1,
        departureStopId: stop.departureStopId,
        arrivalStopId: stop.arrivalStopId,
        departureName,
        arrivalName,
      },
    ];
  });
  protected readonly selectedSegment = computed(() =>
    this.segments().find(({ order }) => String(order) === this.segmentOrder()),
  );
  protected readonly proposedStop = computed(() => {
    const { name, latitude, longitude } = this.formPosition();
    const controls = this.form.controls;
    if (
      !this.selectedSegment() ||
      latitude == null ||
      longitude == null ||
      controls.latitude.invalid ||
      controls.longitude.invalid
    )
      return null;
    return { name: name?.trim() || 'Nuova tappa', latitude, longitude };
  });
  protected readonly loading = signal(false);
  protected readonly loadingDetail = signal(false);
  protected readonly saving = signal(false);
  protected readonly loadError = signal(false);
  protected readonly detailError = signal<string | null>(null);
  protected readonly saveError = signal<string | null>(null);
  protected readonly saved = signal<string | null>(null);
  protected readonly withdrawal = signal<EconomicStopProposal | null>(null);
  protected readonly withdrawalError = signal<string | null>(null);
  protected readonly withdrawalNotice = signal<string | null>(null);
  protected readonly history = signal<{
    title: string;
    entries: EconomicStopProposalHistoryEntry[] | null;
    failed: boolean;
  } | null>(null);
  protected readonly logoutError = signal(false);
  protected readonly status = proposalStatus;
  protected readonly euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });
  private readonly timestamp = new Intl.DateTimeFormat('it-IT', {
    dateStyle: 'short',
    timeStyle: 'medium',
  });
  protected readonly inbox = signal<OperatorInbox | null>(null);
  // Serialize inbox refresh and preference writes so polling cannot overwrite an in-progress update.
  private readonly inboxRequest = signal<'loading' | 'saving' | null>(null);
  protected readonly inboxLoading = computed(() => this.inboxRequest() === 'loading');
  protected readonly inboxBusy = computed(() => this.inboxRequest() !== null);
  protected readonly inboxLoadError = signal(false);
  protected readonly inboxError = signal<string | null>(null);
  protected readonly unreadCount = computed(
    () => this.inbox()?.notifications.filter(({ read }) => !read).length ?? 0,
  );
  protected readonly activityCap = this.builder.nonNullable.control('', [
    Validators.required,
    Validators.pattern(/^(?!00000$)[0-9]{5}$/),
  ]);

  constructor() {
    this.detailRequests
      .pipe(
        switchMap((id) =>
          id ? this.api.publicDetail(id).pipe(catchError(() => of(null))) : of(null),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((detail) => {
        this.loadingDetail.set(false);
        this.detail.set(detail);
        const editing = this.editing();
        if (this.resubmitting() && (!detail?.acceptsEconomicStops || !detail.segments.length)) {
          this.detailError.set('L’itinerario non è più disponibile per nuove proposte.');
        } else if (editing) {
          const current = this.segments().find(
            ({ departureStopId, arrivalStopId }) =>
              departureStopId === editing.stop.departureStopId &&
              arrivalStopId === editing.stop.arrivalStopId,
          );
          this.segmentOrder.set(current ? String(current.order) : '');
        } else if (this.itineraryId() && !detail?.acceptsEconomicStops) {
          this.detailError.set('Itinerario non più disponibile per nuove proposte.');
        }
      });
    this.refresh();
    this.loadInbox();
    interval(30_000)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadInbox());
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
          const selected = preferredItinerary ?? this.itineraryId();
          if (selected)
            this.selectItinerary(itineraries.some(({ id }) => id === selected) ? selected : '');
        },
        error: () => {
          this.loadError.set(true);
          onLoaded?.(false);
        },
      });
  }

  protected showInbox(dialog: HTMLDialogElement): void {
    dialog.showModal();
    this.loadInbox();
  }

  protected loadInbox(): void {
    if (this.inboxBusy()) return;
    this.inboxRequest.set('loading');
    this.inboxLoadError.set(false);
    this.api
      .operatorInbox()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.inboxRequest.set(null)),
      )
      .subscribe({
        next: (inbox) => this.inbox.set(inbox),
        error: () => this.inboxLoadError.set(true),
      });
  }

  protected setActivityCap(cap: string, active: boolean): void {
    if (active && (this.activityCap.invalid || this.inbox()?.caps.includes(cap))) return;
    this.saveInbox(
      this.api.setActivityCap(cap, active),
      'Impossibile aggiornare i CAP di attività.',
      (inbox) => {
        if (active) this.activityCap.reset();
        return {
          ...inbox,
          caps: active ? [...inbox.caps, cap].sort() : inbox.caps.filter((item) => item !== cap),
        };
      },
    );
  }

  protected toggleNotifications(): void {
    const inbox = this.inbox();
    if (!inbox) return;
    const notificationsEnabled = !inbox.notificationsEnabled;
    this.saveInbox(
      this.api.updateNotificationSettings(notificationsEnabled),
      'Impossibile salvare la preferenza sulle notifiche.',
      (current) => ({ ...current, notificationsEnabled }),
    );
  }

  protected readNotification(notification: ItineraryNotification): void {
    if (notification.read) return;
    this.saveInbox(
      this.api.readNotification(notification.id),
      'Impossibile segnare la notifica come letta.',
      (inbox) => ({
        ...inbox,
        notifications: inbox.notifications.map((item) =>
          item.id === notification.id ? { ...item, read: true } : item,
        ),
      }),
    );
  }

  protected openNotification(
    notification: ItineraryNotification,
    dialog: HTMLDialogElement,
    heading: HTMLElement,
  ): void {
    if (!notification.open || this.loading() || this.editing()) return;
    dialog.close();
    this.showWorkspace('compose', heading);
    this.refresh(notification.itineraryId);
  }

  protected openNotifiedProposal(
    notification: ItineraryNotification,
    inboxDialog: HTMLDialogElement,
    historyDialog: HTMLDialogElement,
  ): void {
    if (!notification.proposalId) return;
    inboxDialog.close();
    this.showHistory(notification.proposalId, notification.proposalName ?? '', historyDialog);
  }

  /** Loads current proposal and participation data before acting on an earlier rejection. */
  protected resubmitFromNotification(
    notification: ItineraryNotification,
    inboxDialog: HTMLDialogElement,
    heading: HTMLElement,
  ): void {
    if (notification.outcome !== 'rejected' || !notification.proposalId ||
        this.loading() || this.saving() || this.editing()) return;

    this.inboxError.set(null);
    this.refresh(undefined, (loaded) => {
      if (!inboxDialog.open) return;
      if (!loaded) {
        this.inboxError.set('Impossibile aggiornare la proposta.');
        return;
      }

      const proposal = this.proposals().find(({ stop }) => stop.id === notification.proposalId);
      if (proposal?.status !== 'rejected') {
        this.inboxError.set('Puoi riproporre solo una proposta rifiutata ancora disponibile.');
        return;
      }
      const blocked = this.resubmissionBlock(proposal);
      if (blocked) {
        this.inboxError.set(blocked);
        return;
      }
      inboxDialog.close();
      this.startEditing(proposal, heading);
    });
  }

  protected formatTimestamp(value: string): string {
    return this.timestamp.format(Date.parse(value));
  }

  private saveInbox(
    request: Observable<void>,
    fallback: string,
    update: (inbox: OperatorInbox) => OperatorInbox,
  ): void {
    if (this.inboxBusy() || !this.inbox()) return;
    this.inboxError.set(null);
    this.inboxRequest.set('saving');
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.inboxRequest.set(null)),
      )
      .subscribe({
        next: () => this.inbox.update((inbox) => (inbox ? update(inbox) : inbox)),
        error: (error: HttpErrorResponse) => this.inboxError.set(error.error?.detail ?? fallback),
      });
  }

  protected selectItinerary(id: string): void {
    this.itineraryId.set(id);
    this.detail.set(null);
    this.segmentOrder.set('');
    this.detailError.set(null);
    this.loadingDetail.set(!!id);
    this.detailRequests.next(id);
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

  protected editProposal(proposal: EconomicStopProposal, heading: HTMLElement): void {
    if (this.saving() || this.loading() || this.editing()) return;
    if (proposal.status === 'rejected') {
      if (this.resubmissionBlock(proposal)) return;
    } else if (!this.canEdit(proposal)) {
      return;
    }
    this.startEditing(proposal, heading);
  }

  private startEditing(proposal: EconomicStopProposal, heading: HTMLElement): void {
    this.editing.set(proposal);
    this.saved.set(null);
    this.saveError.set(null);
    const { name, description, latitude, longitude, price } = proposal.stop;
    this.form.reset({ name, description, latitude, longitude, price });
    this.selectItinerary(proposal.itineraryId);
    this.showWorkspace('compose', heading);
  }

  protected showWorkspace(view: 'compose' | 'proposals', heading: HTMLElement): void {
    this.workspaceView.set(view);
    afterNextRender(() => {
      if (this.workspaceView() === view) heading.focus();
    }, { injector: this.injector });
  }

  protected cancelEdit(): void {
    this.editing.set(null);
    this.form.reset();
    this.saveError.set(null);
    this.selectItinerary('');
  }

  protected showWithdrawal(proposal: EconomicStopProposal, dialog: HTMLDialogElement): void {
    if (this.saving() || this.loading() || proposal.status === 'withdrawn') return;
    this.withdrawalError.set(null);
    this.withdrawal.set(proposal);
    dialog.showModal();
  }

  protected withdraw(dialog: HTMLDialogElement): void {
    const proposal = this.withdrawal();
    if (!proposal || this.saving() || this.loading()) return;
    this.withdrawalError.set(null);
    this.withdrawalNotice.set(null);
    this.writeProposal(this.api.withdrawProposal(proposal.stop.id), {
      next: () => {
        if (this.editing()?.stop.id === proposal.stop.id) this.cancelEdit();
        this.withdrawalNotice.set(`«${proposal.stop.name}» ritirata.`);
        dialog.close();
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

  protected setPosition(position: MapCoordinates): void {
    if (this.saving() || !this.selectedSegment()) return;
    this.form.patchValue(position);
  }

  /** Submits the chosen leg and map position, including the loaded revision when editing. */
  protected submit(): void {
    const segment = this.selectedSegment();
    const editing = this.editing();
    const { name, description, latitude, longitude, price } = this.form.getRawValue();
    if (
      this.saving() ||
      this.loading() ||
      this.loadingDetail() ||
      !segment ||
      this.form.invalid ||
      latitude === null ||
      longitude === null ||
      price === null
    )
      return;

    this.saved.set(null);
    this.saveError.set(null);
    const input: EconomicStopInput = {
      itineraryId: this.itineraryId(),
      departureStopId: segment.departureStopId,
      arrivalStopId: segment.arrivalStopId,
      name: name.trim(),
      description: description.trim(),
      latitude,
      longitude,
      price,
    };
    const resubmitting = this.resubmitting();
    const request = !editing
      ? this.api.submitProposal(input)
      : resubmitting
        ? this.api.resubmitProposal(editing.stop.id, input)
        : this.api.reviseProposal(editing.stop.id, input, editing.revision);
    this.writeProposal(request, {
      next: () => {
        if (editing) this.cancelEdit();
        else this.form.reset();
        this.saved.set(
          editing && !resubmitting
            ? 'Modifica inviata e in attesa di approvazione.'
            : 'Proposta inviata e in attesa di approvazione.',
        );
      },
      error: (error) => {
        const fields = error.error?.errors as Record<string, string[]> | undefined;
        this.saveError.set(
          Object.values(fields ?? {})[0]?.[0] ??
            error.error?.detail ??
            (editing && !resubmitting
              ? 'Impossibile salvare la modifica.'
              : 'Impossibile inviare la proposta.'),
        );
      },
    });
  }

  private writeProposal(
    request: Observable<unknown>,
    observer: { next: () => void; error: (error: HttpErrorResponse) => void },
  ): void {
    this.saving.set(true);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: () => {
          observer.next();
          this.refresh();
        },
        error: observer.error,
      });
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
