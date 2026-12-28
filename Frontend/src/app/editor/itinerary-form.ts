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
import { ReactiveFormsModule } from '@angular/forms';
import { map, type Observable } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type { CatalogStop, ItineraryDetail, ItinerarySummary } from '../api/itinerary';
import { itineraryThemes } from '../api/itinerary-theme';
import { bindRequest } from '../api/request';
import { RouteMap } from '../map/route-map';
import { ItineraryDraft } from './itinerary-draft';
import { type EditorStop, StopPicker } from './stop-picker';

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
  protected readonly draft = new ItineraryDraft();
  protected readonly selectedStops = signal<EditorStop[]>([]);
  protected readonly routePreviewStop = signal<CatalogStop | null>(null);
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

  ngOnInit(): void {
    const original = this.original();
    if (!original) return;
    this.draft.participationOpen.reset(original.acceptsEconomicStops ?? false);
    this.draft.loadFields(original);
    // Preserve the first position of a repeated stop in older saved routes.
    this.changeStops([...new Map(original.stops.map((stop) => [stop.id, stop])).values()]);
  }

  /** Prefills the new draft from an owned route. It is persisted only when the editor saves it. */
  protected selectDraftSource(id: string): void {
    this.draft.reset();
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
          this.draft.loadFields(original);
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
    return this.draft.participationOpen.value !== original?.acceptsEconomicStops;
  }

  protected needsConfirmation(): boolean {
    return this.routeChanged() || this.draft.fieldsChanged(this.original());
  }

  /** Sends the ordered selection through the create, draft update, or published revision endpoint. */
  protected save(): void {
    if (this.loading() || this.saving() || this.stopFormOpen()) return;
    const published = this.publishedEdit();
    const fieldsChanged = this.draft.fieldsChanged(this.original());
    const requiresConfirmation = fieldsChanged || this.routeChanged();
    const validateFields = !published || requiresConfirmation;
    if (validateFields) this.draft.form.markAllAsTouched();
    this.draft.saveError.set(null);
    this.draft.stopError.set(null);
    if ((validateFields && this.draft.form.invalid) || !this.canSaveItinerary(requiresConfirmation))
      return;
    this.draft.participationError.set(null);

    this.performWrite(this.submitDraft(fieldsChanged), {
      next: (draft) => this.saved.emit(draft),
      error: (response) => this.draft.showSaveErrors(response),
    });
  }

  private submitDraft(fieldsChanged: boolean): Observable<ItinerarySummary | null> {
    const id = this.original()?.id;
    const source = this.draftSource();
    const participation = {
      acceptsEconomicStops: !source && !this.withdrawnEdit() && this.draft.participationOpen.value,
    };
    const stops = this.selectedStops().map((stop) => stop.change ?? { stopId: stop.id });
    if (id && this.publishedEdit()) {
      // Participation-only edits retain the existing fields, including legacy metadata.
      const fields = fieldsChanged ? this.draft.readFields() : undefined;
      return this.api.proposeRevision(id, stops, participation, fields).pipe(map(() => null));
    }
    const submission = { ...this.draft.readFields(), stops, participation };
    if (!id)
      return this.api.create(source ? { ...submission, sourceItineraryId: source.id } : submission);
    return this.api
      .update(
        id,
        this.withdrawnEdit() ? { ...submission, expectedStatus: 'withdrawn' } : submission,
      )
      .pipe(map(() => null));
  }

  protected changeStops(stops: EditorStop[]): void {
    this.selectedStops.set(stops);
    if (stops.some(({ id }) => id === this.routePreviewStop()?.id)) this.routePreviewStop.set(null);
    this.draft.stopError.set(null);
  }
}
