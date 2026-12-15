import { Component, computed, ElementRef, inject, model, output, signal } from '@angular/core';
import { ItinerariesApi } from '../api/itineraries-api';
import type { ItinerarySummary } from '../api/itinerary';
import { bindRequest } from '../api/request';
import { UiIcon } from '../ui/ui-icon';

/** Both the list and the detail view confirm against the state the editor actually saw. */
@Component({
  selector: 'dialog[appPublicationDialog]',
  exportAs: 'publicationDialog',
  imports: [UiIcon],
  styles: '.actions { justify-content: flex-end; }',
  host: {
    class: 'modal-dialog publication-dialog',
    'aria-labelledby': 'publication-title',
    'aria-describedby': 'publication-description',
    '(cancel)': 'saving() ? $event.preventDefault() : null',
  },
  template: `
    <h2 id="publication-title">
      {{ withdrawing() ? 'Ritirare l’itinerario?' : 'Ripubblicare l’itinerario?' }}
    </h2>
    <p id="publication-description">
      @if (withdrawing()) {
        «{{ target()?.title }}» non sarà più visibile nel catalogo o tramite i link condivisi. La
        partecipazione si chiuderà. Tappe, proposte ed esperienze approvate resteranno salvate.
      } @else {
        «{{ target()?.title }}» tornerà nel catalogo con le esperienze approvate. La partecipazione
        resterà chiusa finché non la riaprirai da Modifica.
      }
    </p>
    @if (error(); as message) {
      <p class="error" role="alert">{{ message }}</p>
    }
    <div class="actions">
      <button
        type="button"
        class="secondary"
        autofocus
        [disabled]="saving()"
        (click)="dialog.close()"
      >
        Annulla
      </button>
      <button
        type="button"
        class="icon-button"
        [class.action-positive]="!withdrawing()"
        [disabled]="saving()"
        (click)="confirm()"
      >
        <app-ui-icon [name]="withdrawing() ? 'archive' : 'publish'" />
        {{ saving() ? 'Salvataggio…' : withdrawing() ? 'Ritira' : 'Ripubblica' }}
      </button>
    </div>
  `,
})
export class PublicationDialog {
  readonly saving = model(false);
  readonly changed = output<ItinerarySummary>();
  protected readonly dialog = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;
  protected readonly target = signal<ItinerarySummary | null>(null);
  protected readonly withdrawing = computed(() => this.target()?.status === 'confirmed');
  protected readonly error = signal<string | null>(null);
  private readonly api = inject(ItinerariesApi);
  private readonly performWrite = bindRequest(this.saving);

  show(itinerary: ItinerarySummary): void {
    if (this.saving() || itinerary.status === 'pending') return;
    this.error.set(null);
    this.target.set(itinerary);
    this.dialog.showModal();
  }

  protected confirm(): void {
    const item = this.target();
    if (!item || !this.dialog.open || this.saving()) return;

    this.error.set(null);
    const withdraw = this.withdrawing();
    const request = withdraw
      ? this.api.withdrawItinerary(item.id)
      : this.api.republishItinerary(item.id);
    this.performWrite(request, {
      next: () => {
        this.dialog.close();
        this.changed.emit({
          id: item.id,
          title: item.title,
          status: withdraw ? 'withdrawn' : 'confirmed',
        });
      },
      error: (response) => {
        this.error.set(
          response.status === 404
            ? 'L’itinerario non è più disponibile.'
            : (response.error?.detail ?? 'Impossibile aggiornare la pubblicazione. Riprova.'),
        );
      },
    });
  }
}
