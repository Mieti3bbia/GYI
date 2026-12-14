import { Component, ElementRef, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { postalCode } from '../stops/validators';
import { DialogClose } from '../ui/dialog-close';
import { UiIcon } from '../ui/ui-icon';
import { InboxState } from './inbox-state';
import { AreaSearch, type OpportunityChoice } from './area-search';
export type { OpportunityChoice } from './area-search';

@Component({
  selector: 'dialog[appOperatorSettings]',
  imports: [DialogClose, ReactiveFormsModule, UiIcon, AreaSearch],
  host: { '(close)': 'active.set(false)' },
  templateUrl: './operator-settings.html',
  styleUrls: ['./operator-settings.css', './activity-caps.css'],
})
export class OperatorSettings {
  readonly composeDisabled = input.required<boolean>();
  readonly chosen = output<OpportunityChoice>();
  private readonly dialog = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;
  protected readonly active = signal(false);
  protected readonly state = inject(InboxState);
  readonly error = this.state.error;
  protected readonly capsVisible = signal(false);
  protected readonly activityCap = new FormControl('', {
    nonNullable: true,
    validators: postalCode,
  });
  get open(): boolean {
    return this.dialog.open;
  }
  showModal(): void {
    this.error.set(null);
    this.capsVisible.set(false);
    this.activityCap.reset();
    this.active.set(true);
    this.dialog.showModal();
    if (!this.state.inbox()) this.state.loadInbox();
  }
  close(): void {
    this.dialog.close();
  }
  protected addCap() {
    if (this.activityCap.invalid) return;
    this.state.setActivityCap(this.activityCap.value, true, () => this.activityCap.reset());
  }
}
