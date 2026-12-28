import { Component, input } from '@angular/core';
import { type ExperiencePackage, packageStatus } from '../api/packages';
import { euros, formatPrice } from './format';

@Component({
  selector: 'app-package-card',
  templateUrl: './package-card.html',
  styleUrl: './package-card.css',
})
export class PackageCard {
  readonly item = input.required<ExperiencePackage>();
  readonly review = input(false);
  protected readonly euros = euros;
  protected readonly formatPrice = formatPrice;
  protected readonly status = packageStatus;
}
