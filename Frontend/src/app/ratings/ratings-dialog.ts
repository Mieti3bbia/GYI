import {
  Component,
  computed,
  ElementRef,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import type { Observable } from 'rxjs';
import type { EconomicStop } from '../api/experiences';
import { RatingsApi, type Ratings, type RatingUpdate } from '../api/ratings-api';
import { LatestRequest } from '../api/request';
import { DialogClose } from '../ui/dialog-close';
import { timestampFormatter } from '../ui/format';
import { UiIcon } from '../ui/ui-icon';
import { RatingSummaryView } from './rating-summary';

/** A single dialog per page. Open it on demand, independently of the visitor's selection. */
@Component({
  selector: 'app-ratings-dialog',
  imports: [DialogClose, RatingSummaryView, UiIcon],
  templateUrl: './ratings-dialog.html',
  styleUrl: './ratings-dialog.css',
})
export class RatingsDialog {
  readonly itineraryId = input<string>();
  readonly refreshed = output<RatingUpdate>();
  private readonly modal = viewChild.required<ElementRef<HTMLDialogElement>>('modal');
  private readonly api = inject(RatingsApi);
  private readonly read = new LatestRequest();
  private readonly write = new LatestRequest();
  protected readonly loading = this.read.busy;
  protected readonly saving = this.write.busy;
  protected readonly experience = signal<EconomicStop | null>(null);
  protected readonly ratings = signal<Ratings | null>(null);
  protected readonly stars = [1, 2, 3, 4, 5];
  protected readonly score = signal(0);
  protected readonly comment = signal('');
  protected readonly length = computed(() => Array.from(this.comment()).length);
  protected readonly confirming = signal(false);
  protected readonly target = signal('');
  protected readonly reason = signal('');
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly formatDate = timestampFormatter('short');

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
    this.comment.set('');
    this.moderate('');
  }

  protected load(): void {
    const item = this.experience();
    if (!item) return;
    this.ratings.set(null);
    this.error.set('');
    this.confirming.set(false);
    this.moderate('');
    this.read.start(this.api.get(item.id, this.itineraryId()), {
      next: (data) => {
        this.ratings.set(data);
        this.score.set(data.mine?.score ?? 0);
        this.comment.set(data.mine?.comment ?? '');
        this.refreshed.emit({
          id: item.id,
          averageScore: data.averageScore,
          ratingCount: data.ratingCount,
        });
      },
      error: ({ status }) =>
        this.error.set(
          status === 404 ? 'Esperienza non disponibile.' : 'Impossibile caricare le valutazioni.',
        ),
    });
  }

  protected save(): void {
    const item = this.experience();
    const score = this.score();
    if (!item || this.itineraryId() || !this.stars.includes(score) || this.length() > 500) return;
    this.change(
      this.api.rate(item.id, score, this.comment().trim() || null),
      this.ratings()?.mine ? 'Valutazione aggiornata.' : 'Valutazione salvata.',
    );
  }

  protected remove(): void {
    const item = this.experience();
    if (!item || !this.ratings()?.mine || !this.confirming() || this.itineraryId()) return;
    this.change(this.api.remove(item.id), 'Valutazione eliminata.');
  }

  protected moderate(commentId: string): void {
    this.target.set(commentId);
    this.reason.set('');
    this.error.set('');
  }

  protected hide(): void {
    const itineraryId = this.itineraryId();
    const item = this.experience();
    const reason = this.reason().trim();
    if (!item || !itineraryId || !this.target() || !reason) return;
    this.change(
      this.api.hide(itineraryId, item.id, this.target(), reason),
      'Commento nascosto. Il voto rimane nella media.',
    );
  }

  private change(request: Observable<void>, success: string): void {
    if (this.saving() || !this.ratings()) return;
    this.error.set('');
    this.notice.set('');
    this.write.start(request, {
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
