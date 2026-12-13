import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  ElementRef,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { finalize, interval, type Observable } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type { ItineraryNotification, OperatorInbox } from '../api/itinerary';
import { postalCode } from '../stops/validators';
import { timestampFormatter } from '../ui/format';

/** Poll and update notification settings independently of the proposal form. */
@Component({
  selector: 'dialog[appOperatorInbox]',
  imports: [ReactiveFormsModule],
  templateUrl: './inbox.html',
  styleUrls: ['./inbox.css', './proposal-list.css'],
})
export class InboxDialog {
  readonly composeDisabled = input.required<boolean>();
  readonly saving = input.required<boolean>();
  readonly compose = output<ItineraryNotification>();
  readonly showProposal = output<ItineraryNotification>();
  readonly resubmit = output<ItineraryNotification>();

  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialog = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;
  protected readonly formatTimestamp = timestampFormatter('medium');
  protected readonly inbox = signal<OperatorInbox | null>(null);
  // Serialize inbox refresh and preference writes so polling cannot overwrite an in-progress update.
  private readonly inboxRequest = signal<'loading' | 'saving' | null>(null);
  protected readonly inboxLoading = computed(() => this.inboxRequest() === 'loading');
  protected readonly inboxBusy = computed(() => this.inboxRequest() !== null);
  protected readonly inboxLoadError = signal(false);
  readonly error = signal<string | null>(null);
  readonly unreadCount = computed(
    () => this.inbox()?.notifications.filter(({ read }) => !read).length ?? 0,
  );
  protected readonly view = signal<'all' | 'unread' | 'settings'>('all');
  protected readonly messages = computed(() => {
    const messages = this.inbox()?.notifications ?? [];
    return this.view() === 'unread' ? messages.filter((message) => !message.read) : messages;
  });
  protected readonly activityCap = new FormControl('', {
    nonNullable: true,
    validators: postalCode,
  });

  constructor() {
    this.loadInbox();
    interval(30_000)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.loadInbox());
  }

  get open(): boolean {
    return this.dialog.open;
  }

  close(): void {
    this.dialog.close();
  }

  showModal(): void {
    this.view.set('all');
    this.dialog.showModal();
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

  private saveInbox(
    request: Observable<void>,
    fallback: string,
    update: (inbox: OperatorInbox) => OperatorInbox,
  ): void {
    if (this.inboxBusy() || !this.inbox()) return;
    this.error.set(null);
    this.inboxRequest.set('saving');
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.inboxRequest.set(null)),
      )
      .subscribe({
        next: () => this.inbox.update((inbox) => (inbox ? update(inbox) : inbox)),
        error: (error: HttpErrorResponse) => this.error.set(error.error?.detail ?? fallback),
      });
  }
}
