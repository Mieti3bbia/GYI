import { Validators } from '@angular/forms';

export const requiredText = [Validators.required, Validators.pattern(/\S/)];
export const postalCode = [Validators.required, Validators.pattern(/^(?!00000$)[0-9]{5}$/)];

export function hasCentPrecision(value: number): boolean {
  return Number.isFinite(value) && Number(value.toFixed(2)) === value;
}
