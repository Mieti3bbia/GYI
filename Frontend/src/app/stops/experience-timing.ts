import { Component, input } from '@angular/core';
import type { EconomicStopTiming } from '../api/itinerary';
import { cancellationText, weekdays } from '../ui/format';
import { UiIcon } from '../ui/ui-icon';

@Component({
  selector: 'app-experience-timing',
  imports: [UiIcon],
  template: `
    @if (timing().durationMinutes != null) {
      <p>Durata: {{ timing().durationMinutes }} min</p>
    }
    @if (timing().availability; as availability) {
      @if (availability.length) {
        <p>Disponibilità:</p>
        <ul>
          @for (range of availability; track $index) {
            <li>{{ weekdays[range.day - 1] }}: {{ range.start }}–{{ range.end }}</li>
          }
        </ul>
        <p>Giorni non indicati: chiuso.</p>
      } @else {
        <p>Disponibilità: chiuso tutti i giorni.</p>
      }
    } @else {
      <p>Disponibilità non specificata.</p>
    }
    <p class="cancellation">
      <app-ui-icon name="clock" />{{ cancellationText(timing().cancellationDeadlineHours) }}
    </p>
  `,
  styles: `
    .cancellation {
      display: flex;
      gap: 0.35rem;
      align-items: flex-start;
    }
    .cancellation app-ui-icon {
      margin-top: 0.13em;
      color: var(--ui-accent);
    }
  `,
})
export class ExperienceTiming {
  readonly timing = input.required<EconomicStopTiming>();
  protected readonly weekdays = weekdays;
  protected readonly cancellationText = cancellationText;
}
