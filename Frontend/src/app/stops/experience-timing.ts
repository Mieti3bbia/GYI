import { Component, input } from '@angular/core';
import type { EconomicStopTiming } from '../api/itinerary';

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
  `,
})
export class ExperienceTiming {
  readonly timing = input.required<EconomicStopTiming>();
  protected readonly weekdays = weekdays;
}
