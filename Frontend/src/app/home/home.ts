import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  FormBuilder,
  FormControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  Validators,
} from '@angular/forms';
import { Router } from '@angular/router';
import { catchError, finalize, of, Subject, switchMap } from 'rxjs';
import {
  FixedStop,
  ItinerariesApi,
  ItineraryDetail,
  ItineraryOpportunity,
  ItinerarySummary,
} from '../api/itineraries-api';
import { DemoSession } from '../auth/demo-session';
import { RouteMap } from '../map/route-map';

@Component({
  imports: [ReactiveFormsModule, RouteMap],
  templateUrl: './home.html',
  styleUrl: './home.css',
})
export class Home {
  private readonly session = inject(DemoSession);
  private readonly api = inject(ItinerariesApi);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly detailRequests = new Subject<string>();

  protected readonly form = inject(NonNullableFormBuilder).group({ email: '', password: '' });
  protected readonly registrationForm = inject(NonNullableFormBuilder).group({
    firstName: ['', [Validators.required, Validators.maxLength(100)]],
    lastName: ['', [Validators.required, Validators.maxLength(100)]],
    email: ['', [Validators.required, Validators.email, Validators.maxLength(254)]],
    password: ['', [Validators.required, Validators.minLength(12), Validators.maxLength(128)]],
  });
  protected readonly opportunityForm = inject(FormBuilder).group({
    latitude: new FormControl<number | null>(null, [
      Validators.required,
      Validators.min(-90),
      Validators.max(90),
    ]),
    longitude: new FormControl<number | null>(null, [
      Validators.required,
      Validators.min(-180),
      Validators.max(180),
    ]),
    radiusKm: new FormControl(25, [Validators.required, Validators.min(0), Validators.max(20016)]),
  });
  protected readonly failed = signal(false);
  protected readonly signingIn = signal(false);
  protected readonly registrationFailed = signal(false);
  protected readonly registering = signal(false);
  protected readonly itineraries = signal<ItinerarySummary[]>([]);
  protected readonly itinerary = signal<ItineraryDetail | null>(null);
  protected readonly selectedId = signal('');
  protected readonly activeStopId = signal<string | null>(null);
  protected readonly loadingCatalog = signal(false);
  protected readonly catalogError = signal(false);
  protected readonly loadingDetail = signal(false);
  protected readonly detailError = signal(false);
  protected readonly searchingOpportunities = signal(false);
  protected readonly opportunitySearchStarted = signal(false);
  protected readonly opportunitySearchError = signal(false);
  protected readonly opportunities = signal<ItineraryOpportunity[]>([]);
  protected readonly emptyStops: readonly FixedStop[] = [];
  protected readonly euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });

  constructor() {
    this.detailRequests
      .pipe(
        switchMap((id) => this.api.publicDetail(id).pipe(catchError(() => of(null)))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((detail) => {
        const confirmed = detail?.status === 'confirmed';
        this.loadingDetail.set(false);
        this.detailError.set(!confirmed);
        this.itinerary.set(confirmed ? detail : null);
      });

    this.loadCatalog();
  }

  protected loadCatalog(): void {
    if (this.loadingCatalog()) return;
    this.loadingCatalog.set(true);
    this.catalogError.set(false);
    this.api
      .publicItineraries()
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loadingCatalog.set(false)),
      )
      .subscribe({
        next: (itineraries) => {
          const confirmed = itineraries.filter(({ status }) => status === 'confirmed');
          this.itineraries.set(confirmed);
          if (confirmed.length) this.selectItinerary(confirmed[0].id);
        },
        error: () => this.catalogError.set(true),
      });
  }

  protected selectItinerary(id: string): void {
    if (!this.itineraries().some((itinerary) => itinerary.id === id)) return;
    this.selectedId.set(id);
    this.itinerary.set(null);
    this.activeStopId.set(null);
    this.detailError.set(false);
    this.loadingDetail.set(true);
    this.detailRequests.next(id);
  }

  protected searchOpportunities(): void {
    if (this.searchingOpportunities()) return;
    if (this.opportunityForm.invalid) {
      this.opportunityForm.markAllAsTouched();
      return;
    }

    const { latitude, longitude, radiusKm } = this.opportunityForm.getRawValue();
    if (latitude === null || longitude === null || radiusKm === null) {
      this.opportunityForm.markAllAsTouched();
      return;
    }
    this.searchingOpportunities.set(true);
    this.opportunitySearchStarted.set(true);
    this.opportunitySearchError.set(false);
    this.opportunities.set([]);
    this.api
      .opportunities(latitude, longitude, radiusKm)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.searchingOpportunities.set(false)),
      )
      .subscribe({
        next: (opportunities) => this.opportunities.set(opportunities),
        error: () => this.opportunitySearchError.set(true),
      });
  }

  protected login(): void {
    if (this.signingIn()) return;
    const { email, password } = this.form.getRawValue();
    this.failed.set(false);
    this.signingIn.set(true);
    this.session
      .login(email, password)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.signingIn.set(false)),
      )
      .subscribe({
        next: ({ id, role }) =>
          void this.router.navigate(role === 'Operator' ? ['/operator'] : ['/editor', id]),
        error: () => this.failed.set(true),
      });
  }

  protected register(): void {
    if (this.registering()) return;
    this.registrationForm.markAllAsTouched();
    if (this.registrationForm.invalid) return;

    this.registrationFailed.set(false);
    this.registering.set(true);
    this.session
      .register(this.registrationForm.getRawValue())
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.registering.set(false)),
      )
      .subscribe({
        next: () => void this.router.navigate(['/operator']),
        error: () => this.registrationFailed.set(true),
      });
  }
}
