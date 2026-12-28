import { Component, input } from '@angular/core';
import type { PlannedVisit } from '../api/itinerary';
import { UiIcon } from '../ui/ui-icon';

const localTime = new Intl.DateTimeFormat('it-IT', {
  dateStyle: 'medium',
  timeStyle: 'short',
  timeZone: 'Europe/Rome',
});

/** Same server-confirmed date, expiry and informational status on the card and in the live summary. */
@Component({
  selector: 'app-visit-status',
  imports: [UiIcon],
  template: `
    @if (visit(); as entry) {
      @if (entry.plannedAt; as date) {
        <strong
          ><app-ui-icon name="calendar" /> Visita ·
          <time [attr.datetime]="date">{{ format(date) }}</time></strong
        >
      }
      @if (entry.cancellationExpiry; as expiry) {
        <p>
          Scadenza · <time [attr.datetime]="expiry">{{ format(expiry) }}</time>
        </p>
      } @else if (entry.cancellationExpiryUnixMilliseconds != null) {
        <p>Scadenza · {{ historicalDate(entry.cancellationExpiryUnixMilliseconds) }}</p>
      }
      @if (entry.cancellationStatus === null) {
        <p>Termine da verificare</p>
      } @else if (entry.cancellationStatus === 'Cancellation deadline expired') {
        <p class="expired"><app-ui-icon name="clock" /> Termine di cancellazione scaduto</p>
        <p>Puoi comunque rimuovere l’esperienza.</p>
      } @else {
        <p class="possible">
          <app-ui-icon name="check" />
          {{ entry.cancellationExpiry ? 'Cancellazione ancora possibile' : 'Sempre cancellabile' }}
        </p>
      }
    } @else {
      <p>Visita non pianificata</p>
    }
  `,
  styles: `
    :host {
      display: grid;
      gap: 0.15rem;
      flex: 1 1 100%;
      padding: 0.55rem 0.65rem;
      border-radius: 0.55rem;
      color: var(--ui-ink);
      background: var(--ui-surface);
      font-size: 0.82rem;
      font-weight: 400;
      font-variant-numeric: tabular-nums;
    }
    app-ui-icon {
      vertical-align: -0.16em;
    }
    .expired,
    .possible {
      font-weight: 650;
    }
    .expired {
      color: var(--ui-warning);
    }
    .possible {
      color: var(--ui-positive);
    }
  `,
})
export class VisitStatus {
  readonly visit = input<PlannedVisit>();
  protected format(value: string): string {
    return localTime.format(Date.parse(value));
  }

  protected historicalDate(milliseconds: number): string {
    return new Date(milliseconds).toLocaleString('it-IT', {
      timeZone: 'Europe/Rome',
      era: 'short',
      year: 'numeric',
      month: 'short',
      day: 'numeric',
      hour: '2-digit',
      minute: '2-digit',
    });
  }
}
