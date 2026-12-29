import { Component, computed, input, linkedSignal, output } from '@angular/core';
import type { RatingInput, Ratings } from '../api/ratings';
import { UiIcon } from '../ui/ui-icon';

/** Keep the visitor's edits local until the server confirms the next snapshot. */
@Component({
  selector: 'form[appRatingForm]',
  imports: [UiIcon],
  host: { '(submit)': 'submit($event)' },
  templateUrl: './rating-form.html',
  styleUrl: './rating-form.css',
})
export class RatingForm {
  readonly ratings = input.required<Pick<Ratings, 'mine'>>({ alias: 'appRatingForm' });
  readonly saving = input.required<boolean>();
  readonly save = output<RatingInput>();
  readonly remove = output<void>();

  protected readonly stars = [1, 2, 3, 4, 5];
  protected readonly limit = 500;
  // Two consecutive experiences can both have mine = null. Each response starts a fresh draft.
  protected readonly score = linkedSignal(() => this.ratings().mine?.score ?? 0);
  protected readonly comment = linkedSignal(() => this.ratings().mine?.comment ?? '');
  protected readonly confirming = linkedSignal({ source: this.ratings, computation: () => false });
  protected readonly locked = computed(() => this.saving() || this.confirming());
  // Match the server's Unicode character count, including emoji.
  protected readonly length = computed(() => Array.from(this.comment()).length);
  protected readonly tooLong = computed(() => this.length() > this.limit);
  protected readonly canSave = computed(
    () => !this.locked() && this.stars.includes(this.score()) && !this.tooLong(),
  );

  protected submit(event: Event): void {
    event.preventDefault();
    if (this.canSave())
      this.save.emit({ score: this.score(), comment: this.comment().trim() || null });
  }
}
