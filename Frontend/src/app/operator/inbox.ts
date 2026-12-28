import { Component, computed, ElementRef, inject, input, output, signal } from '@angular/core';
import type { ItineraryNotification } from '../api/itinerary';
import { InboxState } from './inbox-state';
import { PackageHistory } from './package-history';
import { timestampFormatter } from '../ui/format';
import { DialogClose } from '../ui/dialog-close';

@Component({
  selector: 'dialog[appOperatorInbox]',
  imports: [DialogClose, PackageHistory],
  templateUrl: './inbox.html',
  styleUrls: ['./inbox.css', './proposal-list.css'],
})
export class InboxDialog {
  readonly composeDisabled = input.required<boolean>();
  readonly saving = input.required<boolean>();
  readonly compose = output<ItineraryNotification>();
  readonly showProposal = output<ItineraryNotification>();
  readonly resubmit = output<ItineraryNotification>();

  private readonly dialog = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;
  protected readonly formatTimestamp = timestampFormatter('medium');
  protected readonly state = inject(InboxState);
  readonly error = this.state.error;
  readonly unreadCount = this.state.unreadCount;
  protected readonly view = signal<'all' | 'unread'>('all');
  protected readonly messages = computed(() => {
    const messages = this.state.inbox()?.notifications ?? [];
    return this.view() === 'unread' ? messages.filter((message) => !message.read) : messages;
  });
  get open(): boolean {
    return this.dialog.open;
  }

  close(): void {
    this.dialog.close();
  }

  showModal(): void {
    this.view.set('all');
    this.dialog.showModal();
    this.error.set(null);
    this.state.loadInbox();
  }
}
