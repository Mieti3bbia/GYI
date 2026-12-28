import { Component, inject, input, model, output, signal } from '@angular/core';
import type { ExperiencePackage } from '../api/itinerary';
import { PackagesApi } from '../api/packages-api';
import { bindRequest } from '../api/request';
import { PackageCard } from '../ui/package-card';

@Component({
  selector: 'app-package-review',
  imports: [PackageCard],
  template: `
    <div class="row">
      <h2 id="editor-packages-heading">Pacchetti di esperienze ({{ packages().length }})</h2>
      <button type="button" class="secondary" [disabled]="saving()" (click)="changed.emit()">
        Aggiorna
      </button>
    </div>
    @if (!open() && !readOnly()) {
      <p>Riapri la partecipazione per approvare nuovi pacchetti.</p>
    }
    @for (offer of packages(); track offer.id + ':' + offer.revision) {
      <app-package-card [item]="offer" [review]="true">
        @if (offer.status === 'pending' && !readOnly()) {
          @if (rejecting() === offer.id) {
            <label class="field"
              >Motivo del rifiuto
              <textarea
                #reason
                required
                [disabled]="saving()"
                (input)="message.set(reason.value.trim())"
              ></textarea>
            </label>
            <div class="actions">
              <button
                type="button"
                class="danger"
                [disabled]="saving() || !message()"
                (click)="decide(offer, false)"
              >
                Conferma rifiuto
              </button>
              <button
                type="button"
                class="secondary"
                [disabled]="saving()"
                (click)="rejecting.set(null)"
              >
                Annulla
              </button>
            </div>
          } @else {
            <div class="actions">
              <button
                type="button"
                class="action-positive"
                [disabled]="!open() || saving()"
                (click)="decide(offer, true)"
              >
                {{ offer.revision > 1 ? 'Approva modifica' : 'Approva pacchetto' }}
              </button>
              <button
                type="button"
                class="secondary danger"
                [disabled]="saving()"
                (click)="rejecting.set(offer.id); message.set('')"
              >
                Rifiuta
              </button>
            </div>
          }
          @if (error()?.id === offer.id) {
            <p class="error" role="alert">{{ error()?.text }}</p>
          }
        }
      </app-package-card>
    }
  `,
  styles: ':host {display: grid; gap: 1rem; min-width: 0;}',
})
export class PackageReview {
  readonly packages = input.required<readonly ExperiencePackage[]>();
  readonly open = input.required<boolean>();
  readonly readOnly = input(false);
  readonly saving = model(false);
  readonly changed = output<void>();
  private readonly api = inject(PackagesApi);
  private readonly perform = bindRequest(this.saving);
  protected readonly rejecting = signal<string | null>(null);
  protected readonly message = signal('');
  protected readonly error = signal<{ id: string; text: string } | null>(null);

  protected decide(offer: ExperiencePackage, approve: boolean): void {
    if (this.saving() || this.readOnly() || (approve ? !this.open() : !this.message())) return;
    this.error.set(null);
    const request = this.api.reviewPackage(
      offer,
      approve ? { approve: true } : { approve: false, reason: this.message() },
    );
    this.perform(request, {
      next: () => {
        this.rejecting.set(null);
        this.message.set('');
        this.changed.emit();
      },
      error: (response) =>
        this.error.set({
          id: offer.id,
          text: response.error?.detail ?? 'Decisione non registrata. Riprova.',
        }),
    });
  }
}
