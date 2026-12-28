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
  template: `
    @let field = control();
    @let id = inputId();
    <div class="field">
      <label [for]="id">Termine di cancellazione (ore prima dell’inizio)</label>
      <input
        [id]="id"
        [formControl]="field"
        inputmode="numeric"
        placeholder="Nessun termine"
        [attr.aria-invalid]="field.invalid || null"
        [attr.aria-describedby]="id + '-help'"
      />
      @if (field.invalid) {
        <small class="error" [id]="id + '-help'" role="alert">
          Inserisci un numero intero di ore da 0 a 2.147.483.647.
        </small>
      } @else {
        <small [id]="id + '-help'">
          Lascia vuoto per consentire la cancellazione in qualsiasi momento. Con 0 ore è possibile
          cancellare fino all’inizio dell’esperienza.
        </small>
      }
    </div>
  `,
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
