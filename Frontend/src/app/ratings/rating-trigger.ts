import { Component, computed, input } from '@angular/core';
import type { EconomicStop } from '../api/experiences';
import { UiIcon } from '../ui/ui-icon';
import { RatingSummaryView } from './rating-summary';
import type { RatingsDialog } from './ratings-dialog';

/** Both lists link the button to the summary and open their page's single dialog. */
@Component({
  selector: 'button[appRatingTrigger]',
  imports: [RatingSummaryView, UiIcon],
  host: {
    type: 'button',
    class: 'secondary rating-trigger',
    'aria-haspopup': 'dialog',
    '[attr.aria-label]': 'label()',
    '[attr.aria-describedby]': 'summaryId()',
    '(click)': 'dialog().open(experience())',
  },
  template: `
    <app-rating-summary [id]="summaryId()" [ratings]="experience()" />
    @if (moderation()) {
      Commenti
    } @else {
      <span>Valuta <app-ui-icon name="chevron" /></span>
    }
  `,
  styles: `
    span {
      display: inline-flex;
      align-items: center;
      gap: 0.15rem;
      color: var(--ui-experience);
    }
  `,
})
export class RatingTrigger {
  readonly dialog = input.required<RatingsDialog>({ alias: 'appRatingTrigger' });
  readonly experience = input.required<EconomicStop>();
  protected readonly moderation = computed(() => !!this.dialog().itineraryId());
  protected readonly summaryId = computed(() => 'ratings-' + this.experience().id);
  protected readonly label = computed(
    () => (this.moderation() ? 'Valutazioni e commenti per ' : 'Valuta ') + this.experience().name,
  );
}
