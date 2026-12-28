import { Component, ElementRef, inject, model, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { EconomicStopsApi } from '../api/economic-stops-api';
import type { EconomicStop } from '../api/experiences';
import { bindRequest } from '../api/request';
import { DialogClose } from '../ui/dialog-close';
import { DeadlineField, deadlineControl, deadlineHours } from './deadline-field';

/** Allows a change even when the route has closed or the proposal is no longer editable. */
@Component({
  selector: 'dialog[appDeadlineDialog]',
  imports: [DeadlineField, DialogClose, FormsModule],
  host: { '(cancel)': 'saving() && $event.preventDefault()' },
  templateUrl: './deadline-dialog.html',
})
export class DeadlineDialog {
  readonly saving = model(false);
  readonly saved = output<string>();
  protected readonly stop = signal<EconomicStop | null>(null);
  protected readonly hours = deadlineControl();
  protected readonly error = signal<string | null>(null);
  protected readonly dialog = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;
  private readonly api = inject(EconomicStopsApi);
  private readonly write = bindRequest(this.saving);

  show(stop: EconomicStop): void {
    this.stop.set(stop);
    this.error.set(null);
    this.hours.reset(stop.cancellationDeadlineHours?.toString() ?? '');
    this.dialog.showModal();
  }

  protected changed(): boolean {
    return (
      this.hours.valid &&
      deadlineHours(this.hours) !== (this.stop()?.cancellationDeadlineHours ?? null)
    );
  }

  protected save(): void {
    const stop = this.stop();
    if (!stop || this.saving() || !this.changed()) return;
    this.error.set(null);
    this.write(this.api.setCancellationDeadline(stop.id, deadlineHours(this.hours)), {
      next: () => {
        this.dialog.close();
        this.saved.emit(stop.name);
      },
      error: (error) =>
        this.error.set(
          error.status === 404
            ? 'Proposta non disponibile. Aggiorna l’elenco.'
            : 'Impossibile aggiornare il termine. Riprova.',
        ),
    });
  }
}
