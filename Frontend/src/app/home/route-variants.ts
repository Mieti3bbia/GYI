import { Component, input, output } from '@angular/core';
import type { EconomicStop } from '../api/economic-stops-api';

@Component({
  selector: 'app-route-variants',
  template: `
    <fieldset class="route-variants">
      <legend>Esperienze opzionali verso {{ arrivalName() }}</legend>
      @for (variant of variants(); track variant.id) {
        <label>
          <input
            type="checkbox"
            #selection
            [checked]="selected().has(variant.id)"
            (change)="toggled.emit({ id: variant.id, checked: selection.checked })"
          />
          <span>
            <strong>{{ variant.name }}</strong>
            <small>{{ variant.description }}</small>
            <small>{{
              variant.price === 0 ? 'Gratuita' : euros.format(variant.price) + ' a persona'
            }}</small>
          </span>
        </label>
      }
    </fieldset>
  `,
  styles: `
    fieldset {
      gap: 0.45rem;
      margin: 0.4rem 0 0.65rem 1rem;
      border-inline-start: 2px solid #d5dfd1;
      padding-inline-start: 0.75rem;
      font-size: 0.87rem;
    }
    legend {
      font-weight: 650;
    }
    label {
      display: flex;
      align-items: start;
      gap: 0.45rem;
    }
    input {
      width: auto;
      accent-color: #215a44;
    }
    small {
      display: block;
      font-weight: 400;
    }
  `,
})
export class RouteVariants {
  readonly arrivalName = input.required<string>();
  readonly variants = input.required<EconomicStop[]>();
  readonly selected = input.required<ReadonlySet<string>>();
  readonly toggled = output<{ id: string; checked: boolean }>();
  protected readonly euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });
}
