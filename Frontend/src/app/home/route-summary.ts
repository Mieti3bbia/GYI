import { Component, input } from '@angular/core';
import type { EconomicStop, ExperiencePackage } from '../api/itinerary';
import { euros, experiencePrice, formatPrice } from '../ui/format';
import { UiIcon } from '../ui/ui-icon';
import type { VisitPlan } from './visit-plan';
import { ExperienceTiming } from '../stops/experience-timing';

/** Both the live preview and the public link render the same visit plan and cost breakdown. */
@Component({
  selector: 'app-route-summary',
  imports: [ExperienceTiming, UiIcon],
  templateUrl: './route-summary.html',
  styleUrls: ['./route-total.css', './summary.css'],
})
export class RouteSummary {
  readonly visitPlan = input.required<VisitPlan>();
  readonly unavailable = input<readonly string[]>([]);
  protected readonly euros = euros;
  protected readonly experiencePrice = experiencePrice;
  protected readonly formatPrice = formatPrice;

  protected chargeLabel(item: EconomicStop | ExperiencePackage): string {
    return 'pricingType' in item
      ? experiencePrice(item)
      : 'Pacchetto · ' + euros.format(item.price);
  }
}
