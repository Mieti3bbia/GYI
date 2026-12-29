import { Component, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import type { Observable } from 'rxjs';
import type { EconomicStop } from '../api/experiences';
import type { RatingInput, Ratings, RatingUpdate } from '../api/ratings';
import { RatingsApi } from '../api/ratings-api';
import { bindRequest, LatestRequest } from '../api/request';
import { DialogClose } from '../ui/dialog-close';
import { RatingComments, type HideComment } from './rating-comments';
import { RatingForm } from './rating-form';
import { RatingSummaryView } from './rating-summary';

/** One dialog per page. Reads can be replaced while a write must finish before closing. */
@Component({
  selector: 'app-ratings-dialog',
  imports: [DialogClose, RatingSummaryView, RatingForm, RatingComments],
  templateUrl: './ratings-dialog.html',
  styleUrl: './ratings-dialog.css',
})
export class RatingsDialog {
  readonly itineraryId = input<string>();
  readonly refreshed = output<RatingUpdate>();
  private readonly modal = viewChild.required<ElementRef<HTMLDialogElement>>('modal');
  private readonly api = inject(RatingsApi);
  private readonly read = new LatestRequest();
  protected readonly loading = this.read.busy;
  protected readonly saving = signal(false);
  private readonly write = bindRequest(this.saving);

  protected readonly experience = signal<EconomicStop | null>(null);
  protected readonly ratings = signal<Ratings | null>(null);
  protected readonly error = signal('');
  protected readonly notice = signal('');

  open(experience: EconomicStop): void {
    this.experience.set(experience);
    this.notice.set('');
    this.load();
    this.modal().nativeElement.showModal();
  }

  protected reset(): void {
    if (this.modal().nativeElement.open) return;
    this.read.cancel();
    this.experience.set(null);
    this.ratings.set(null);
    this.error.set('');
    this.notice.set('');
  }

  protected load(): void {
    const item = this.experience();
    if (!item) return;
    this.ratings.set(null);
    this.error.set('');
    this.read.start(this.api.get(item.id, this.itineraryId()), {
      next: (data) => {
        this.ratings.set(data);
        const { averageScore, ratingCount } = data;
        this.refreshed.emit({ id: item.id, averageScore, ratingCount });
      },
      error: ({ status }) =>
        this.error.set(
          status === 404 ? 'Esperienza non disponibile.' : 'Impossibile caricare le valutazioni.',
        ),
    });
  }

  protected save({ score, comment }: RatingInput): void {
    const item = this.experience();
    if (!item || this.itineraryId()) return;
    this.change(
      this.api.rate(item.id, score, comment),
      this.ratings()?.mine ? 'Valutazione aggiornata.' : 'Valutazione salvata.',
    );
  }

  protected remove(): void {
    const item = this.experience();
    if (!item || !this.ratings()?.mine || this.itineraryId()) return;
    this.change(this.api.remove(item.id), 'Valutazione eliminata.');
  }

  protected hide({ commentId, reason }: HideComment): void {
    const itineraryId = this.itineraryId();
    const item = this.experience();
    if (!item || !itineraryId) return;
    this.change(
      this.api.hide(itineraryId, item.id, commentId, reason),
      'Commento nascosto. Il voto rimane nella media.',
    );
  }

  private change(request: Observable<void>, success: string): void {
    if (this.saving() || !this.ratings()) return;
    this.error.set('');
    this.notice.set('');
    this.write(request, {
      next: () => {
        this.notice.set(success);
        this.load();
      },
      error: ({ status, error }) =>
        this.error.set(
          status === 404
            ? 'I dati sono cambiati. Riapri le valutazioni per aggiornarle.'
            : (error?.errors?.comment?.[0] ?? error?.detail ?? 'Operazione non riuscita. Riprova.'),
        ),
    });
  }
}
