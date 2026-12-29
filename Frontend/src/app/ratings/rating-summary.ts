import { Component, input } from '@angular/core';
import type { RatingSummary } from '../api/ratings-api';
import { UiIcon } from '../ui/ui-icon';

const score = new Intl.NumberFormat('it-IT', {
  minimumFractionDigits: 1,
  maximumFractionDigits: 1,
});

@Component({
  selector: 'app-rating-summary',
  imports: [UiIcon],
  template: `
    @let mean = ratings().averageScore;
    @let count = ratings().ratingCount;
    <app-ui-icon name="star" />
    @if (mean != null && count) {
      <strong>{{ format(mean) }}</strong>
      <span>· {{ count }} {{ count === 1 ? 'voto' : 'voti' }}</span>
    } @else {
      <span>Nessun voto</span>
    }
  `,
  styles: `
    :host {
      display: inline-flex;
      align-items: center;
      gap: 0.3em;
      font-variant-numeric: tabular-nums;
    }
    app-ui-icon {
      color: light-dark(#ae6200, #ffc75e);
    }
    span {
      color: var(--ui-muted);
      font-weight: 500;
    }
  `,
})
export class RatingSummaryView {
  readonly ratings = input.required<Partial<RatingSummary>>();
  protected readonly format = score.format;
}
