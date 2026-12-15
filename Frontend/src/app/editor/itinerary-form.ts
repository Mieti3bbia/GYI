import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  computed,
  DestroyRef,
  inject,
  input,
  model,
  OnInit,
  output,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
} from '@angular/forms';
import { map, type Observable } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type { CatalogStop, DraftInput, ItineraryDetail, ItinerarySummary } from '../api/itinerary';
import { itineraryTheme, itineraryThemes } from '../api/itinerary-theme';
import { bindRequest } from '../api/request';
import { RouteMap } from '../map/route-map';
import { type EditorStop, StopPicker } from './stop-picker';

function requiredText(control: AbstractControl<string>) {
  return control.value.trim() ? null : { required: true };
}

@Component({
  selector: 'div[appItineraryForm]',
  imports: [ReactiveFormsModule, RouteMap, StopPicker],
  templateUrl: './itinerary-form.html',
  styleUrls: ['./itinerary-form.css', './map-card.css'],
})
export class ItineraryForm implements OnInit {
  readonly original = input.required<ItineraryDetail | null>();
  readonly itineraryGroups =
    input.required<readonly { title: string; id: string; items: ItinerarySummary[] }[]>();
  readonly loading = input.required<boolean>();
  readonly listError = input.required<boolean>();
  readonly saving = model(false);
  readonly retry = output<void>();
  readonly cancelled = output<void>();
  readonly saved = output<ItinerarySummary | null>();

  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly performWrite = bindRequest(this.saving);
  protected readonly themes = itineraryThemes;
  protected readonly fields = [
    { key: 'title', label: 'Titolo' },
    { key: 'theme', label: 'Tema' },
    { key: 'description', label: 'Descrizione' },
    { key: 'geographicArea', label: 'Area geografica' },
  ] as const;
  protected readonly form = inject(NonNullableFormBuilder).group({
    title: ['', requiredText],
    theme: [
      '',
      (control: AbstractControl<string>) =>
        itineraryTheme(control.value) ? null : { required: true },
    ],
    description: ['', requiredText],
    geographicArea: ['', requiredText],
  });
  protected readonly saveError = signal<string | null>(null);
  protected readonly selectedStops = signal<EditorStop[]>([]);
  protected readonly routePreviewStop = signal<CatalogStop | null>(null);
  protected readonly stopError = signal<string | null>(null);
  protected readonly draftSource = signal<{ id: string; loading: boolean; error?: string } | null>(
    null,
  );
  protected readonly editing = computed(() => !!this.original());
  protected readonly publishedEdit = computed(() => this.original()?.status === 'confirmed');
  protected readonly withdrawnEdit = computed(() => this.original()?.status === 'withdrawn');
  private readonly routeChanged = computed(() => {
    const original = this.original()?.stops;
    if (!original) return false;
    const stops = this.selectedStops();
    return (
      stops.length !== original.length ||
      stops.some((stop, index) => stop.id !== original[index]?.id)
    );
  });
  protected readonly stopFormOpen = signal(false);
  protected readonly participationOpen = new FormControl(false, { nonNullable: true });
  protected readonly participationError = signal<string | null>(null);

  ngOnInit(): void {
    const draft = this.original();
    if (!draft) return;
    this.participationOpen.reset(draft.acceptsEconomicStops ?? false);
    this.fillItineraryFields(draft);
    // Preserve the first position of a repeated stop in older saved routes.
    this.changeStops([...new Map(draft.stops.map((stop) => [stop.id, stop])).values()]);
  }

  /** Prefills the new draft from an owned route. It is persisted only when the editor saves it. */
  protected selectDraftSource(id: string): void {
    this.form.reset();
    this.participationOpen.reset(false);
    this.participationError.set(null);
    this.saveError.set(null);
    this.stopFormOpen.set(false);
    this.changeStops([]);
    if (!id) {
      this.draftSource.set(null);
      return;
    }

    const selection = { id, loading: true };
    this.draftSource.set(selection);
    this.api
      .detail(id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (original) => {
          // Ignore a response for a selection the editor has since changed or left.
          if (this.draftSource() !== selection) return;
          this.fillItineraryFields(original);
          this.changeStops(original.stops);
          this.draftSource.set({ id, loading: false });
        },
        error: (response: HttpErrorResponse) => {
          if (this.draftSource() !== selection) return;
          this.draftSource.set({
            id,
            loading: false,
            error:
              response.status === 404 || response.status === 403
                ? 'L’itinerario originale non esiste più o non è accessibile.'
                : 'Impossibile caricare l’itinerario originale. Cambia la selezione e riprova.',
          });
        },
      });
  }

  protected canSaveItinerary(requiresConfirmation: boolean): boolean {
    const source = this.draftSource();
    if (source?.loading || source?.error || this.selectedStops().length < 2) return false;
    if (!this.publishedEdit() || requiresConfirmation) return true;
    const original = this.original();
    return this.participationOpen.value !== original?.acceptsEconomicStops;
  }

  private fieldsChanged(): boolean {
    const original = this.original();
    return (
      original !== null &&
      this.fields.some(({ key }) => this.form.controls[key].value !== (original[key] ?? ''))
    );
  }

  protected needsConfirmation(): boolean {
    return this.routeChanged() || this.fieldsChanged();
  }

  /** Sends the ordered selection through the create, draft update, or published revision endpoint. */
  protected save(): void {
    if (this.loading() || this.saving() || this.stopFormOpen()) return;
    const published = this.publishedEdit();
    const fieldsChanged = this.fieldsChanged();
    const validateFields = !published || fieldsChanged || this.routeChanged();
    if (validateFields) this.form.markAllAsTouched();
    this.saveError.set(null);
    this.stopError.set(null);
    if (
      (validateFields && this.form.invalid) ||
      !this.canSaveItinerary(this.routeChanged() || fieldsChanged)
    )
      return;
    this.participationError.set(null);

    this.performWrite(this.submitDraft(fieldsChanged), {
      next: (draft) => this.saved.emit(draft),
      error: (response) => this.showSaveErrors(response),
    });
  }

  private submitDraft(fieldsChanged: boolean): Observable<ItinerarySummary | null> {
    const id = this.original()?.id;
    const source = this.draftSource();
    const participation = {
      acceptsEconomicStops: !source && !this.withdrawnEdit() && this.participationOpen.value,
    };
    const stops = this.selectedStops().map((stop) => stop.change ?? { stopId: stop.id });
    if (id && this.publishedEdit() && !fieldsChanged)
      return this.api.proposeRevision(id, stops, participation).pipe(map(() => null));
    const values = this.form.getRawValue();
    const fields: DraftInput = { ...values, theme: itineraryTheme(values.theme)! };
    const submission = { ...fields, stops, participation };
    if (!id)
      return this.api.create(source ? { ...submission, sourceItineraryId: source.id } : submission);
    if (this.withdrawnEdit())
      return this.api
        .update(id, { ...submission, expectedStatus: 'withdrawn' })
        .pipe(map(() => null));
    const update = this.publishedEdit()
      ? this.api.proposeRevision(id, stops, participation, fields)
      : this.api.update(id, submission);
    return update.pipe(map(() => null));
  }

  protected changeStops(stops: EditorStop[]): void {
    this.selectedStops.set(stops);
    if (stops.some(({ id }) => id === this.routePreviewStop()?.id)) this.routePreviewStop.set(null);
    this.stopError.set(null);
  }

  private fillItineraryFields(draft: ItineraryDetail): void {
    this.form.reset({
      title: draft.title,
      description: draft.description,
      theme: draft.theme ?? '',
      geographicArea: draft.geographicArea ?? '',
    });
  }

  private showSaveErrors(response: HttpErrorResponse): void {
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

  protected fieldError(key: keyof DraftInput): string | null {
    const control = this.form.controls[key];
    if (!control.touched) return null;
    return (
      control.getError('server') ?? (control.hasError('required') ? 'Campo obbligatorio.' : null)
    );
  }
}
