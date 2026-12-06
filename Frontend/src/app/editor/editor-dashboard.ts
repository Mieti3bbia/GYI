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
  FixedStop,
  ItinerariesApi,
  ItineraryDetail,
  ItinerarySummary,
  StopDetails,
  StopPosition,
} from '../api/itineraries-api';
import { DemoSession } from '../auth/demo-session';
import { RouteMap } from '../map/route-map';
import { ProposalReview } from './proposal-review';
import { EditorStop, StopPicker } from './stop-picker';
import { StopForm } from './stop-form';

function requiredText(control: AbstractControl<string>) {
  return control.value.trim() ? null : { required: true };
}

@Component({
  imports: [
    ReactiveFormsModule,
    RouterLink,
    NgTemplateOutlet,
    StopPicker,
    StopForm,
    RouteMap,
    ProposalReview,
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
  protected readonly activeTab = signal<'itineraries' | 'create' | 'revision' | 'stop'>(
    'itineraries',
  );
  protected readonly itineraryGroups = computed(() => {
    const items = this.itineraries();
    const publishedOnly = this.activeTab() === 'revision';
    return [
      { id: 'drafts', title: 'Bozze', items: items.filter(({ status }) => status === 'pending') },
      {
        id: 'published',
        title: 'Pubblicati',
        items: items.filter(({ status }) => status === 'confirmed'),
      },
    ].filter((group) => group.items.length && (!publishedOnly || group.id === 'published'));
  });
  protected readonly loading = signal(false);
  protected readonly listError = signal(false);
  protected readonly saving = signal(false);
  protected readonly saveError = signal<string | null>(null);
  protected readonly detail = signal<ItineraryDetail | null>(null);
  protected readonly confirmError = signal<string | null>(null);
  protected readonly opening = signal(false);
  protected readonly detailError = signal<string | null>(null);
  protected readonly detailId = signal<string | null>(null);
  protected readonly dashboardLink = ['/editor', this.session.id];
  protected readonly selectedStops = signal<EditorStop[]>([]);
  protected readonly stopError = signal<string | null>(null);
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
  protected readonly catalogStopPreview = signal<FixedStop[]>([]);
  protected readonly catalogStopSaved = signal<CatalogStop | null>(null);
  protected readonly catalogStopError = signal<string | null>(null);
  protected readonly participationOpen = new FormControl(false, { nonNullable: true });
  protected readonly participationError = signal<string | null>(null);
  protected readonly deleteTarget = signal<ItinerarySummary | null>(null);
  protected readonly deleteError = signal<string | null>(null);
  protected readonly deletedTitle = signal<string | null>(null);

  constructor() {
    this.route.paramMap
      .pipe(
        map((params) => params.get('id')),
        distinctUntilChanged(),
        switchMap((id) => {
          this.activeTab.set('itineraries');
          this.editing.set(false);
          this.stopFormOpen.set(false);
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
    this.saving.set(true);
    this.api
      .deleteItinerary(itinerary.id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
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
        error: (response: HttpErrorResponse) => {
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

  protected canSaveItinerary(): boolean {
    if (this.selectedStops().length < 2) return false;
    if (!this.publishedEdit() || this.needsConfirmation()) return true;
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

  protected save(): void {
    if (this.loading() || this.saving() || this.stopFormOpen()) return;
    const published = this.publishedEdit();
    const fieldsChanged = this.fieldsChanged();
    const validateFields = !published || fieldsChanged;
    if (validateFields) this.form.markAllAsTouched();
    this.saveError.set(null);
    this.stopError.set(null);
    if ((validateFields && this.form.invalid) || !this.canSaveItinerary()) return;
    this.participationError.set(null);
    const participation = { acceptsEconomicStops: this.participationOpen.value };

    const id = this.editing() ? this.detailId() : null;
    const fields = this.form.getRawValue();
    const stops = this.selectedStops().map((stop) => stop.change ?? { stopId: stop.id });
    const request: Observable<ItinerarySummary | null> = id
      ? (published
          ? this.api.proposeRevision(id, stops, participation, fieldsChanged ? fields : undefined)
          : this.api.update(id, { ...fields, stops, participation })
        ).pipe(map(() => null))
      : this.api.create({ ...fields, stops, participation });
    this.saving.set(true);
    request
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: (draft) => {
          if (draft) {
            void this.router.navigate(['/editor', draft.id]);
          } else if (id === this.detailId()) {
            if (this.editingRoute) {
              void this.router.navigate(['/editor', id], { replaceUrl: true });
            } else {
              this.editing.set(false);
              this.saved.set(true);
              this.reloadDetail.next();
            }
          }
        },
        error: (response: HttpErrorResponse) => {
          if (id !== this.detailId()) return;
          const errors = response.error?.errors;
          const stopKey = Object.keys(errors ?? {}).find((key) => /^(stopIds|stops)/i.test(key));
          const stopMessage = stopKey ? errors[stopKey]?.[0] : null;
          if (typeof stopMessage === 'string') this.stopError.set(stopMessage);
          let hasFieldError = typeof stopMessage === 'string';
          const participationKey = Object.keys(errors ?? {}).find((key) =>
            /^participation\./i.test(key),
          );
          if (participationKey && typeof errors[participationKey]?.[0] === 'string') {
            this.participationError.set(errors[participationKey][0]);
            hasFieldError = true;
          }
          for (const { key } of this.fields) {
            const message = errors?.[key]?.[0];
            if (typeof message === 'string') {
              this.form.controls[key].setErrors({ server: message });
              hasFieldError = true;
            }
          }
          if (!hasFieldError)
            this.saveError.set(response.error?.detail ?? this.writeError(response));
        },
      });
  }

  protected changeStops(stops: EditorStop[]): void {
    this.selectedStops.set(stops);
    this.stopError.set(null);
  }

  protected editItinerary(draft: ItineraryDetail): void {
    this.form.reset({
      title: draft.title,
      description: draft.description,
      theme: draft.theme ?? '',
      geographicArea: draft.geographicArea ?? '',
    });
    this.changeStops([...new Map(draft.stops.map((stop) => [stop.id, stop])).values()]);
    this.saved.set(false);
    this.saveError.set(null);
    this.participationError.set(null);
    this.editing.set(true);
  }

  protected cancelEdit(): void {
    const id = this.detailId();
    if (this.editingRoute && id) {
      void this.router.navigate(['/editor', id], { replaceUrl: true });
      return;
    }
    this.activeTab.set('itineraries');
    this.editing.set(false);
    this.stopFormOpen.set(false);
  }

  protected showCatalogStopForm(): void {
    this.cancelEdit();
    this.activeTab.set('stop');
    this.catalogStopSaved.set(null);
    this.catalogStopError.set(null);
    this.catalogStopPreview.set([]);
  }

  protected showRevision(): void {
    this.cancelEdit();
    this.activeTab.set('revision');
    this.loadItineraries();
  }

  protected openEdit(id: string): void {
    void this.router.navigate(['/editor', id, 'modifica']);
  }

  protected previewCatalogStop(details: StopPosition | null): void {
    this.catalogStopPreview.set(
      details
        ? [
            {
              ...details,
              id: 'preview',
              name: details.name || 'Nuova tappa',
              cap: null,
              price: 0,
              municipality: null,
              province: null,
              sourceUrl: null,
            },
          ]
        : [],
    );
  }

  protected saveCatalogStop(details: StopDetails): void {
    if (this.saving()) return;
    this.catalogStopError.set(null);
    this.saving.set(true);
    this.api
      .createStop(details)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: (stop) => {
          this.catalogStopSaved.set(stop);
          this.catalogStopPreview.set([stop]);
        },
        error: (response: HttpErrorResponse) => {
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
    this.saving.set(true);

    this.api
      .confirm(itinerary.id)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: () => {
          if (this.detailId() === itinerary.id) this.reloadDetail.next();
        },
        error: (response: HttpErrorResponse) => {
          if (this.detailId() === itinerary.id)
            this.confirmError.set(
              response.error?.detail ?? 'Impossibile confermare l’itinerario. Riprova.',
            );
        },
      });
  }

  protected saveParticipation(itinerary: ItineraryDetail): void {
    if (this.saving()) return;
    const acceptsEconomicStops = this.participationOpen.value;
    this.participationError.set(null);
    this.saving.set(true);
    this.api
      .updateParticipation(itinerary.id, { acceptsEconomicStops })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: () => {
          if (this.detailId() !== itinerary.id) return;
          this.saved.set(true);
          this.detail.update((current) =>
            current ? { ...current, acceptsEconomicStops } : current,
          );
        },
        error: (response: HttpErrorResponse) => {
          if (this.detailId() !== itinerary.id) return;
          this.participationError.set(
            response.error?.detail ?? 'Impossibile aggiornare la partecipazione.',
          );
        },
      });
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
