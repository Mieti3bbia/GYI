import { Component, input } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';

// Keep invalid text visible. Browsers can silently turn invalid numeric input into an empty value.
export function deadlineControl() {
  return new FormControl('', {
    nonNullable: true,
    validators: [Validators.pattern(/^\d+$/), Validators.max(2147483647)],
  });
}

export function deadlineHours(control: FormControl<string>): number | null {
  return control.value === '' ? null : Number(control.value);
}

@Component({
  selector: 'app-deadline-field',
  imports: [ReactiveFormsModule],
  templateUrl: './deadline-field.html',
  styles: `
    small:not(.error) {
      color: var(--ui-muted);
    }
  `,
})
export class DeadlineField {
  readonly control = input.required<FormControl<string>>();
  readonly inputId = input.required<string>();
}
