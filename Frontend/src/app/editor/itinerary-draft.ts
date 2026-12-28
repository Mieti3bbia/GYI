import type { HttpErrorResponse } from '@angular/common/http';
import { inject, signal } from '@angular/core';
import { type AbstractControl, FormControl, NonNullableFormBuilder } from '@angular/forms';
import type { DraftInput, ItineraryDetail } from '../api/itinerary';
import { itineraryTheme } from '../api/itinerary-theme';

function requiredText(control: AbstractControl<string>) {
  return control.value.trim() ? null : { required: true };
}

/** Editable fields, participation and validation feedback shared by creation and revision. */
export class ItineraryDraft {
  readonly fields = [
    { key: 'title', label: 'Titolo' },
    { key: 'theme', label: 'Tema' },
    { key: 'description', label: 'Descrizione' },
    { key: 'geographicArea', label: 'Area geografica' },
  ] as const;
  readonly form = inject(NonNullableFormBuilder).group({
    title: ['', requiredText],
    theme: [
      '',
      (control: AbstractControl<string>) =>
        itineraryTheme(control.value) ? null : { required: true },
    ],
    description: ['', requiredText],
    geographicArea: ['', requiredText],
  });
  readonly saveError = signal<string | null>(null);
  readonly stopError = signal<string | null>(null);
  readonly participationOpen = new FormControl(false, { nonNullable: true });
  readonly participationError = signal<string | null>(null);

  reset(): void {
    this.form.reset();
    this.participationOpen.reset(false);
    this.participationError.set(null);
    this.saveError.set(null);
  }

  fieldsChanged(original: ItineraryDetail | null): boolean {
    return (
      original !== null &&
      this.fields.some(({ key }) => this.form.controls[key].value !== (original[key] ?? ''))
    );
  }

  readFields(): DraftInput {
    const values = this.form.getRawValue();
    return { ...values, theme: itineraryTheme(values.theme)! };
  }

  loadFields(draft: ItineraryDetail): void {
    this.form.reset({
      title: draft.title,
      description: draft.description,
      theme: draft.theme ?? '',
      geographicArea: draft.geographicArea ?? '',
    });
  }

  showSaveErrors(response: HttpErrorResponse): void {
    const errors: Record<string, string[]> = response.error?.errors ?? {};
    const keys = Object.keys(errors);
    let hasFieldError = false;
    const groupedErrors = [
      { pattern: /^(stopIds|stops)/i, target: this.stopError },
      { pattern: /^participation\./i, target: this.participationError },
    ];
    for (const { pattern, target } of groupedErrors) {
      const key = keys.find((key) => pattern.test(key));
      const message = key ? errors[key]?.[0] : null;
      if (typeof message === 'string') {
        target.set(message);
        hasFieldError = true;
      }
    }
    for (const { key } of this.fields) {
      const message = errors[key]?.[0];
      if (typeof message === 'string') {
        this.form.controls[key].setErrors({ server: message });
        hasFieldError = true;
      }
    }
    if (!hasFieldError) this.saveError.set(response.error?.detail ?? this.writeError(response));
  }

  private writeError(response: HttpErrorResponse): string {
    if (response.status === 401 || response.status === 403) {
      return 'Accesso editor necessario. Torna alla home ed effettua il login.';
    }
    if (response.status === 404) return 'L’itinerario non è più modificabile.';
    return 'Impossibile salvare l’itinerario. Riprova.';
  }

  fieldError(key: keyof DraftInput): string | null {
    const control = this.form.controls[key];
    if (!control.touched) return null;
    return (
      control.getError('server') ?? (control.hasError('required') ? 'Campo obbligatorio.' : null)
    );
  }
}
