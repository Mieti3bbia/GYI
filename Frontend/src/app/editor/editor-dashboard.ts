import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { finalize, forkJoin } from 'rxjs';
import { DraftDetail, DraftSummary, FixedStop, ItinerariesApi } from '../api/itineraries-api';
import { AuthSession } from '../auth/auth-session';
import { StopMap } from './stop-map';

function requiredText(control: AbstractControl<string>) {
  if (!control.value.trim()) return { required: true };
  return control.value.includes('\0') ? { invalidCharacter: true } : null;
}

function finiteNumber(control: AbstractControl<number | null>) {
  return control.value === null || Number.isFinite(control.value) ? null : { invalidNumber: true };
}

@Component({
  imports: [ReactiveFormsModule, StopMap],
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
  private readonly builder = inject(FormBuilder);
  protected readonly stopForm = this.builder.group({
    name: this.builder.nonNullable.control('', requiredText),
    description: this.builder.nonNullable.control('', requiredText),
    latitude: this.builder.control<number | null>(null, [
      Validators.required, Validators.min(-90), Validators.max(90), finiteNumber,
    ]),
    longitude: this.builder.control<number | null>(null, [
      Validators.required, Validators.min(-180), Validators.max(180), finiteNumber,
    ]),
  });
  protected readonly drafts = signal<DraftSummary[]>([]);
  protected readonly selected = signal<DraftDetail | null>(null);
  protected readonly stops = signal<FixedStop[]>([]);
  protected readonly editingStop = signal<FixedStop | null>(null);
  protected readonly stopSaving = signal(false);
  protected readonly stopError = signal<string | null>(null);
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
    if (this.saving() || this.stopSaving()) return;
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
    if (this.opening() || this.stopSaving()) return;
    this.opening.set(true);
    this.selected.set(null);
    this.error.set(null);
    forkJoin([this.api.detail(id), this.api.stops(id)])
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.opening.set(false)),
      )
      .subscribe({
        next: ([draft, stops]) => {
          this.selected.set(draft);
          this.stops.set(stops);
          this.resetStopForm();
        },
        error: () => this.error.set('Impossibile aprire la bozza. Riprova.'),
      });
  }

  protected editStop(stop: FixedStop): void {
    if (this.stopSaving()) return;
    this.editingStop.set(stop);
    this.stopError.set(null);
    this.stopForm.reset(stop);
  }

  protected resetStopForm(): void {
    this.editingStop.set(null);
    this.stopError.set(null);
    this.stopForm.reset({ name: '', description: '', latitude: null, longitude: null });
  }

  protected saveStop(): void {
    const draft = this.selected();
    if (!draft || this.stopSaving() || this.saving()) return;
    this.stopForm.markAllAsTouched();
    this.stopError.set(null);
    const { name, description, latitude, longitude } = this.stopForm.getRawValue();
    if (this.stopForm.invalid || latitude === null || longitude === null) return;
    const input = { name: name.trim(), description: description.trim(), latitude, longitude };
    const editing = this.editingStop();
    const request = editing
      ? this.api.updateStop(draft.id, editing.id, input)
      : this.api.createStop(draft.id, input);
    this.stopSaving.set(true);
    request.pipe(
      takeUntilDestroyed(this.destroyRef),
      finalize(() => this.stopSaving.set(false)),
    ).subscribe({
      next: (stop) => {
        this.stops.update((stops) => editing
          ? stops.map((item) => item.id === stop.id ? stop : item)
          : [...stops, stop]);
        this.resetStopForm();
      },
      error: (response: HttpErrorResponse) => this.stopError.set(
        response.status === 404
          ? 'Bozza o tappa non disponibile. Riapri la bozza e riprova.'
          : 'Impossibile salvare la tappa. Controlla i dati e riprova.',
      ),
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
