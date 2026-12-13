import { HttpErrorResponse } from '@angular/common/http';
import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  AbstractControl,
  FormControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
} from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import {
  catchError,
  distinctUntilChanged,
  EMPTY,
  finalize,
  map,
  Observable,
  startWith,
  Subject,
  switchMap,
} from 'rxjs';
import {
  CatalogStop,
  DraftInput,
  EconomicStop,
  ItinerariesApi,
  ItineraryDetail,
  ItinerarySummary,
  StopDetails,
} from '../api/itineraries-api';
import { DemoSession } from '../auth/demo-session';
import { type MapStop, RouteMap } from '../map/route-map';
import { Navbar } from '../ui/navbar';
import { UiIcon } from '../ui/ui-icon';
import { ProposalReview } from './proposal-review';
import { EditorStop, StopPicker } from './stop-picker';
import { StopForm, type StopPreview } from './stop-form';

function requiredText(control: AbstractControl<string>) {
  return control.value.trim() ? null : { required: true };
}

/** Coordinates the editor's saved routes, published revisions, and catalog stop creation. */
@Component({
  imports: [
    ReactiveFormsModule,
    RouterLink,
    NgTemplateOutlet,
    StopPicker,
    StopForm,
    RouteMap,
    ProposalReview,
    Navbar,
    UiIcon,
  ],
  templateUrl: './editor-dashboard.html',
  styleUrl: './editor-dashboard.css',
})
export class EditorDashboard {
  private readonly api = inject(ItinerariesApi);
  private readonly session = inject(DemoSession);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reloadDetail = new Subject<void>();
  private readonly editingRoute = this.route.snapshot.data['edit'] === true;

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
  protected readonly itineraries = signal<ItinerarySummary[]>([]);
  protected readonly activeTab = signal<'itineraries' | 'create' | 'stop'>('itineraries');
  protected readonly itineraryGroups = computed(() => {
    const items = this.itineraries();
    return [
      { id: 'drafts', title: 'Bozze', items: items.filter(({ status }) => status === 'pending') },
      {
        id: 'published',
        title: 'Pubblicati',
        items: items.filter(({ status }) => status === 'confirmed'),
      },
    ].filter((group) => group.items.length);
  });
  protected readonly listQuery = signal('');
  protected readonly matchingGroups = computed(() => {
    const query = this.listQuery().trim().toLocaleLowerCase('it');
    return this.itineraryGroups()
      .map((group) => ({
        ...group,
        items: group.items.filter(({ title }) => title.toLocaleLowerCase('it').includes(query)),
      }))
      .filter(({ items }) => items.length);
  });
  protected readonly loading = signal(false);
  protected readonly listError = signal(false);
  protected readonly saving = signal(false);
  protected readonly saveError = signal<string | null>(null);
  protected readonly detail = signal<ItineraryDetail | null>(null);
  protected readonly proposalPreview = signal<EconomicStop | null>(null);
  // Route changes can leave archived proposals on segments that no longer exist.
  protected readonly previewSegment = computed(() => {
    const stop = this.proposalPreview();
    return stop
      ? this.detail()?.segments.find(
          (segment) =>
            segment.departureStopId === stop.departureStopId &&
            segment.arrivalStopId === stop.arrivalStopId,
        ) ?? null
      : null;
  });
  protected readonly confirmError = signal<string | null>(null);
  protected readonly opening = signal(false);
  protected readonly detailError = signal<string | null>(null);
  protected readonly detailId = signal<string | null>(null);
  protected readonly dashboardLink = ['/editor', this.session.id];
  protected readonly selectedStops = signal<EditorStop[]>([]);
  protected readonly routePreviewStop = signal<CatalogStop | null>(null);
  protected readonly stopError = signal<string | null>(null);
  protected readonly draftSource = signal<{ id: string; loading: boolean; error?: string } | null>(
    null,
  );
  protected readonly editing = signal(false);
  protected readonly publishedEdit = computed(
    () => this.editing() && this.detail()?.status === 'confirmed',
  );
  protected readonly routeChanged = computed(() => {
    const original = this.detail()?.stops;
    if (!original) return false;
    const stops = this.selectedStops();
    return (
      stops.length !== original.length ||
      stops.some((stop, index) => stop.id !== original[index]?.id)
    );
  });
  protected readonly stopFormOpen = signal(false);
  protected readonly saved = signal(false);
  protected readonly logoutError = signal(false);
  protected readonly catalogStopPreview = signal<MapStop[]>([]);
  protected readonly catalogStopSaved = signal<CatalogStop | null>(null);
  protected readonly catalogStopError = signal<string | null>(null);
  protected readonly participationOpen = new FormControl(false, { nonNullable: true });
  protected readonly participationError = signal<string | null>(null);
  protected readonly deleteTarget = signal<ItinerarySummary | null>(null);
  protected readonly deleteError = signal<string | null>(null);
  protected readonly deletedTitle = signal<string | null>(null);

  constructor() {
    // The editor's own route parameter opens the workspace list. An itinerary ID loads its detail.
    this.route.paramMap
      .pipe(
        map((params) => params.get('id')),
        distinctUntilChanged(),
        switchMap((id) => {
          this.resetEdit();
          this.proposalPreview.set(null);
          this.saved.set(false);
          this.confirmError.set(null);
          this.participationError.set(null);
          this.detail.set(null);
          this.detailError.set(null);
          if (id === null || id === this.session.id) {
            this.detailId.set(null);
            this.loadItineraries();
            return EMPTY;
          }

          this.deletedTitle.set(null);
          this.detailId.set(id);
          return this.reloadDetail.pipe(
            startWith(undefined),
            switchMap(() => {
              this.proposalPreview.set(null);
              this.detail.set(null);
              this.detailError.set(null);
              this.opening.set(true);
              return this.api.detail(id).pipe(
                catchError((error: HttpErrorResponse) => {
                  this.detailError.set(
                    error.status === 404
                      ? 'Itinerario non trovato.'
                      : 'Impossibile aprire l’itinerario.',
                  );
                  return EMPTY;
                }),
                finalize(() => this.opening.set(false)),
              );
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((itinerary) => {
        this.participationOpen.reset(itinerary.acceptsEconomicStops ?? false);
        this.detail.set(itinerary);
        if (this.editingRoute) this.editItinerary(itinerary);
      });
  }

  protected loadItineraries(): void {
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
        next: (itineraries) => this.itineraries.set(itineraries),
        error: () => this.listError.set(true),
      });
  }

  protected requestDeletion(itinerary: ItinerarySummary, dialog: HTMLDialogElement): void {
    if (this.saving()) return;
    this.deleteError.set(null);
    this.deleteTarget.set(itinerary);
    dialog.showModal();
  }

  protected deleteItinerary(dialog: HTMLDialogElement, heading: HTMLElement): void {
    const itinerary = this.deleteTarget();
    if (!itinerary || !dialog.open || this.saving()) return;

    this.deleteError.set(null);
    this.performWrite(this.api.deleteItinerary(itinerary.id), {
      next: () => {
        dialog.close();
        this.itineraries.update((items) => items.filter(({ id }) => id !== itinerary.id));
        this.deletedTitle.set(itinerary.title);
        if (this.detailId() === itinerary.id) {
          void this.router.navigate(this.dashboardLink).then(() => heading.focus());
        } else {
          heading.focus();
        }
      },
      error: (response) => {
        this.deleteError.set(
          response.status === 404
            ? 'L’itinerario non è più disponibile.'
            : (response.error?.detail ?? 'Impossibile eliminare l’itinerario. Riprova.'),
        );
      },
    });
  }

  protected newDraft(): void {
    this.cancelEdit();
    this.form.reset();
    this.participationOpen.reset(false);
    this.participationError.set(null);
    this.saveError.set(null);
    this.changeStops([]);
    this.saved.set(false);
    this.activeTab.set('create');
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
    const original = this.detail();
    return this.participationOpen.value !== original?.acceptsEconomicStops;
  }

  private fieldsChanged(): boolean {
    const original = this.detail();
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
    const validateFields = !published || fieldsChanged;
    if (validateFields) this.form.markAllAsTouched();
    this.saveError.set(null);
    this.stopError.set(null);
    if (
      (validateFields && this.form.invalid) ||
      !this.canSaveItinerary(this.routeChanged() || fieldsChanged)
    )
      return;
    this.participationError.set(null);
    const source = this.draftSource();
    const participation = { acceptsEconomicStops: !source && this.participationOpen.value };

    const id = this.editing() ? this.detailId() : null;
    const fields = this.form.getRawValue();
    const stops = this.selectedStops().map((stop) => stop.change ?? { stopId: stop.id });
    const submission = { ...fields, stops, participation };
    const request: Observable<ItinerarySummary | null> = id
      ? (published
          ? this.api.proposeRevision(id, stops, participation, fieldsChanged ? fields : undefined)
          : this.api.update(id, submission)
        ).pipe(map(() => null))
      : this.api.create(source ? { ...submission, sourceItineraryId: source.id } : submission);
    this.performWrite(request, {
      next: (draft) => {
        if (draft) {
          void this.router.navigate(['/editor', draft.id]);
        } else if (id === this.detailId()) {
          this.confirmError.set(null);
          if (this.editingRoute) {
            void this.router.navigate(['/editor', id], { replaceUrl: true });
          } else {
            this.editing.set(false);
            this.saved.set(true);
            this.reloadDetail.next();
          }
        }
      },
      error: (response) => {
        if (id === this.detailId()) this.showSaveErrors(response);
      },
    });
  }

  protected changeStops(stops: EditorStop[]): void {
    this.selectedStops.set(stops);
    if (stops.some(({ id }) => id === this.routePreviewStop()?.id)) this.routePreviewStop.set(null);
    this.stopError.set(null);
  }

  /** Loads editorial fields and preserves the first position of each stop in older saved routes. */
  protected editItinerary(draft: ItineraryDetail): void {
    this.fillItineraryFields(draft);
    this.changeStops([...new Map(draft.stops.map((stop) => [stop.id, stop])).values()]);
    this.saved.set(false);
    this.saveError.set(null);
    this.participationError.set(null);
    this.editing.set(true);
  }

  private fillItineraryFields(draft: ItineraryDetail): void {
    this.form.reset({
      title: draft.title,
      description: draft.description,
      theme: draft.theme ?? '',
      geographicArea: draft.geographicArea ?? '',
    });
  }

  protected cancelEdit(): void {
    const id = this.detailId();
    if (this.editingRoute && id) {
      void this.router.navigate(['/editor', id], { replaceUrl: true });
      return;
    }
    this.resetEdit();
  }

  private resetEdit(): void {
    this.activeTab.set('itineraries');
    this.draftSource.set(null);
    this.editing.set(false);
    this.stopFormOpen.set(false);
    this.routePreviewStop.set(null);
  }

  protected showCatalogStopForm(): void {
    this.cancelEdit();
    this.activeTab.set('stop');
    this.catalogStopSaved.set(null);
    this.catalogStopError.set(null);
    this.catalogStopPreview.set([]);
  }

  protected openEdit(id: string): void {
    void this.router.navigate(['/editor', id, 'modifica']);
  }

  protected previewCatalogStop(details: StopPreview | null): void {
    this.catalogStopPreview.set(
      details ? [{ ...details, id: 'preview', name: details.name || 'Nuova tappa' }] : [],
    );
  }

  protected saveCatalogStop(details: StopDetails): void {
    if (this.saving()) return;
    this.catalogStopError.set(null);
    this.performWrite(this.api.createStop(details), {
      next: (stop) => {
        this.catalogStopSaved.set(stop);
        this.catalogStopPreview.set([stop]);
      },
      error: (response) => {
        const errors = response.error?.errors as Record<string, string[]> | undefined;
        this.catalogStopError.set(
          response.error?.detail ??
            Object.values(errors ?? {})[0]?.[0] ??
            (response.status === 401
              ? 'Accedi come editor per salvare la tappa.'
              : 'Impossibile salvare la tappa.'),
        );
      },
    });
  }

  protected confirmItinerary(itinerary: ItineraryDetail): void {
    if (this.saving() || this.editing() || itinerary.status !== 'pending') return;
    this.confirmError.set(null);
    this.saved.set(false);
    this.performWrite(this.api.confirm(itinerary.id), {
      next: () => {
        if (this.detailId() === itinerary.id) this.reloadDetail.next();
      },
      error: (response) => {
        if (this.detailId() === itinerary.id)
          this.confirmError.set(
            response.error?.detail ?? 'Impossibile confermare l’itinerario. Riprova.',
          );
      },
    });
  }

  private performWrite<T>(
    request: Observable<T>,
    observer: { next: (result: T) => void; error: (response: HttpErrorResponse) => void },
  ): void {
    this.saving.set(true);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe(observer);
  }

  private showSaveErrors(response: HttpErrorResponse): void {
    const errors = response.error?.errors;
    const keys = Object.keys(errors ?? {});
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
      const message = errors?.[key]?.[0];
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

  protected retryDetail(): void {
    this.reloadDetail.next();
  }

  protected revealProposalOnMap(map: HTMLElement): void {
    map.scrollIntoView?.({ block: 'nearest' });
  }

  protected logout(): void {
    this.logoutError.set(false);
    this.session
      .logout()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => void this.router.navigate(['/home']),
        error: () => this.logoutError.set(true),
      });
  }
}
