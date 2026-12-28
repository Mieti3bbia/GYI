import { Component, input } from '@angular/core';
import { type ExperiencePackage, packageStatus } from '../api/itinerary';
import { euros, formatPrice } from './format';

@Component({
  selector: 'app-package-card',
  template: `
    @let offer = item();
    @if (offer.activeVersion; as live) {
      <section class="live" aria-label="Versione attiva">
        <div class="row">
          <strong>Versione {{ live.revision }} · Attiva</strong>
          <strong>{{ euros.format(live.price) }} a persona</strong>
        </div>
        <span>{{ live.name }} · {{ live.departureName }} → {{ live.arrivalName }}</span>
        <small>
          @for (item of live.experiences; track item.id; let last = $last) {
            {{ item.name }}{{ last ? '' : ' + ' }}
          }
        </small>
      </section>
    }
    @if (offer.revision > 1) {
      <small class="version">
        {{ offer.status === 'approved' ? 'Versione attiva' : 'Modifica' }} · Versione
        {{ offer.revision }}
      </small>
    }
    <div class="row">
      <h3>{{ offer.name }}</h3>
      <span class="status-tag" [attr.data-status]="offer.status">{{ status[offer.status] }}</span>
    </div>
    <p>
      {{ review() ? offer.operatorName : offer.itineraryTitle }} · {{ offer.departureName }} →
      {{ offer.arrivalName }}
    </p>
    <ul>
      @for (experience of offer.experiences; track experience.id) {
        <li class="row">
          {{ experience.name }} <span>{{ formatPrice(experience.price) }}</span>
        </li>
      }
    </ul>
    <div class="row price">
      <strong>{{ euros.format(offer.price) }} a persona</strong>
      @if (offer.status !== 'unavailable') {
        <span
          >Risparmio di {{ euros.format(offer.individualTotal - offer.price) }} su
          {{ euros.format(offer.individualTotal) }}</span
        >
      }
    </div>
    @if (offer.status === 'unavailable') {
      <p class="error">
        Una delle esperienze è cambiata o è stata ritirata. Questa versione richiede un
        aggiornamento e una nuova approvazione.
      </p>
    }
    @if (offer.rejectionReason) {
      <p class="review-message">
        <strong>Motivo del rifiuto</strong> · {{ offer.rejectionReason }}
      </p>
    }
    <ng-content />
  `,
  styles: `
    :host {
      display: grid;
      gap: 0.6rem;
      min-width: 0;
      overflow-wrap: anywhere;
      border-radius: var(--ui-radius-large);
      border: 1px solid var(--ui-line);
      background: var(--ui-surface);
      padding: 1.15rem;
    }
    .live {
      display: grid;
      gap: 0.3rem;
      padding: 0.8rem;
      border-radius: var(--ui-radius);
      border: 1px solid var(--ui-line);
    }
    .version,
    .live small {
      color: var(--ui-muted);
      font-weight: 600;
    }
    .live strong {
      color: var(--ui-accent);
    }
    ul {
      list-style: none;
      padding: 0;
      margin: 0.25rem 0;
      color: var(--ui-muted);
      font-size: 0.92rem;
    }
    li + li {
      margin-top: 0.3rem;
    }
    .price {
      padding: 0.6rem 0.8rem;
      border-radius: var(--ui-radius);
      background: var(--ui-accent-soft);
      color: var(--ui-accent);
    }
    .price span {
      font-size: 0.85rem;
    }
    .status-tag[data-status='unavailable'] {
      background: var(--ui-danger-soft);
      color: var(--ui-danger);
    }
  `,
})
export class PackageCard {
  readonly item = input.required<ExperiencePackage>();
  readonly review = input(false);
  protected readonly euros = euros;
  protected readonly formatPrice = formatPrice;
  protected readonly status = packageStatus;
}
