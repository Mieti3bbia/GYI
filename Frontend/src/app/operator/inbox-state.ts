import { computed, inject, Injectable, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { interval, type Observable } from 'rxjs';
import { EconomicStopsApi } from '../api/economic-stops-api';
import type { ActivityArea, ItineraryNotification, OperatorInbox } from '../api/itinerary';
import { bindRequest } from '../api/request';

/** One poller for the operator workspace, shared by settings and messages. */
@Injectable()
export class InboxState {
  private readonly api = inject(EconomicStopsApi);
  readonly inbox = signal<OperatorInbox | null>(null);
  // Serialize inbox refresh and preference writes so polling cannot overwrite an in-progress update.
  readonly inboxLoading = signal(false);
  private readonly saving = signal(false);
  readonly inboxBusy = computed(() => this.inboxLoading() || this.saving());
  private readonly load = bindRequest(this.inboxLoading);
  private readonly save = bindRequest(this.saving);
  readonly inboxLoadError = signal(false);
  readonly error = signal<string | null>(null);
  readonly unreadCount = computed(
    () => this.inbox()?.notifications.filter(({ read }) => !read).length ?? 0,
  );

  constructor() {
    this.loadInbox();
    interval(30_000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.loadInbox());
  }

  loadInbox(): void {
    if (this.inboxBusy()) return;
    this.inboxLoadError.set(false);
    this.load(this.api.operatorInbox(), {
      next: (inbox) => this.inbox.set(inbox),
      error: () => this.inboxLoadError.set(true),
    });
  }

  setArea(area: ActivityArea | null): void {
    this.saveInbox(
      this.api.setActivityArea(area),
      'Impossibile aggiornare il raggio di attività.',
      (inbox) => ({ ...inbox, area }),
    );
  }

  setActivityCap(cap: string, active: boolean, onAdded?: () => void): void {
    if (active && this.inbox()?.caps.includes(cap)) return;
    this.saveInbox(
      this.api.setActivityCap(cap, active),
      'Impossibile aggiornare i CAP di attività.',
      (inbox) => {
        if (active) onAdded?.();
        return {
          ...inbox,
          caps: active ? [...inbox.caps, cap].sort() : inbox.caps.filter((item) => item !== cap),
        };
      },
    );
  }

  toggleNotifications(): void {
    const inbox = this.inbox();
    if (!inbox) return;
    const notificationsEnabled = !inbox.notificationsEnabled;
    this.saveInbox(
      this.api.updateNotificationSettings(notificationsEnabled),
      'Impossibile salvare la preferenza sulle notifiche.',
      (current) => ({ ...current, notificationsEnabled }),
    );
  }

  readNotification(notification: ItineraryNotification): void {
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
    this.save(request, {
      next: () => this.inbox.update((inbox) => (inbox ? update(inbox) : inbox)),
      error: (error) => this.error.set(error.error?.detail ?? fallback),
    });
  }
}
