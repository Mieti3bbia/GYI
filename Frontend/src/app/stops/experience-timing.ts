import { Component, input } from '@angular/core';
import type { EconomicStopTiming } from '../api/itinerary';
import { UiIcon } from '../ui/ui-icon';

export function cancellationText(hours: number | null | undefined): string {
  if (hours == null) return 'Cancellazione possibile in qualsiasi momento.';
  if (hours === 0) return 'Cancellazione possibile fino all’inizio dell’esperienza.';
  return `Cancellazione possibile fino a ${hours} ${hours === 1 ? 'ora' : 'ore'} prima dell’inizio.`;
}

export const weekdays = [
  'Lunedì',
  'Martedì',
  'Mercoledì',
  'Giovedì',
  'Venerdì',
  'Sabato',
  'Domenica',
];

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
