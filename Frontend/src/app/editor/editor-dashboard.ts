import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { DraftDetail, DraftSummary, ItinerariesApi } from '../api/itineraries-api';
import { AuthSession } from '../auth/auth-session';

function requiredText(control: AbstractControl<string>) {
  if (!control.value.trim()) return { required: true };
  return control.value.includes('\0') ? { invalidCharacter: true } : null;
}

@Component({
  imports: [ReactiveFormsModule],
  templateUrl: './editor-dashboard.html',
})
export class EditorDashboard {
  private readonly api = inject(ItinerariesApi);
  private readonly session = inject(AuthSession);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly fields = [
    { key: 'title', label: 'Titolo' },
    { key: 'theme', label: 'Tema' },
    { key: 'description', label: 'Descrizione' },
    { key: 'geographicArea', label: 'Area geografica' },
  ] as const;
  protected readonly form = inject(NonNullableFormBuilder).group({
    title: ['', requiredText],
    theme: ['', requiredText],
    description: ['', requiredText],
    geographicArea: ['', requiredText],
  });
  protected readonly drafts = signal<DraftSummary[]>([]);
  protected readonly selected = signal<DraftDetail | null>(null);
  protected readonly loading = signal(false);
  protected readonly listError = signal(false);
  protected readonly opening = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly saved = signal(false);

  constructor() {
    this.loadDrafts();
  }

  protected loadDrafts(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.listError.set(false);
    this.api
      .mine()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: (drafts) => this.drafts.set(drafts),
        error: () => this.listError.set(true),
      });
  }

  protected save(): void {
    if (this.saving()) return;
    this.form.markAllAsTouched();
    this.error.set(null);
    this.saved.set(false);
    if (this.form.invalid) return;
    this.saving.set(true);
    this.api
      .create(this.form.getRawValue())
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: (draft) => {
          this.form.reset();
          this.saved.set(true);
          this.loadDrafts();
          this.open(draft.id);
        },
        error: (response: HttpErrorResponse) =>
          this.error.set(
            response.status === 409
              ? 'Esiste già un itinerario con questo titolo.'
              : 'Impossibile salvare la bozza. Riprova.',
          ),
      });
  }

  protected open(id: string): void {
    if (this.opening()) return;
    this.opening.set(true);
    this.selected.set(null);
    this.error.set(null);
    this.api
      .detail(id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.opening.set(false)),
      )
      .subscribe({
        next: (draft) => this.selected.set(draft),
        error: () => this.error.set('Impossibile aprire la bozza. Riprova.'),
      });
  }

  protected logout(): void {
    this.session
      .logout()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => void this.router.navigate(['/home']),
        error: () => this.error.set('Impossibile terminare la sessione. Riprova.'),
      });
  }
}
