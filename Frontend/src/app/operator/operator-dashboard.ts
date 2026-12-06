import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { catchError, finalize, forkJoin, of, Subject, switchMap } from 'rxjs';
import {
  EconomicStopProposal,
  ItinerariesApi,
  ItineraryDetail,
  proposalStatus,
} from '../api/itineraries-api';
import { DemoSession } from '../auth/demo-session';
import { RouteMap, type MapCoordinates } from '../map/route-map';

const requiredText = [Validators.required, Validators.pattern(/\S/)];

function amount(control: AbstractControl<number | null>) {
  const price = control.value;
  return price !== null && Number.isFinite(price) && Number(price.toFixed(2)) === price
    ? null
    : { amount: true };
}

@Component({
  imports: [ReactiveFormsModule, RouteMap, RouterLink],
  templateUrl: './operator-dashboard.html',
  styleUrl: './operator-dashboard.css',
})
export class OperatorDashboard {
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  private readonly session = inject(DemoSession);
  private readonly detailRequests = new Subject<string>();
  private readonly builder = inject(FormBuilder);

  protected readonly form = this.builder.group({
    name: this.builder.nonNullable.control('', requiredText),
    description: this.builder.nonNullable.control('', requiredText),
    latitude: this.builder.control<number | null>(null, [
      Validators.required,
      Validators.min(-90),
      Validators.max(90),
    ]),
    longitude: this.builder.control<number | null>(null, [
      Validators.required,
      Validators.min(-180),
      Validators.max(180),
    ]),
    price: this.builder.control<number | null>(null, [
      amount,
      Validators.min(0),
      Validators.max(9999999.99),
    ]),
  });
  private readonly formPosition = toSignal(this.form.valueChanges, {
    initialValue: this.form.value,
    equal: (previous, current) =>
      previous.name === current.name &&
      previous.latitude === current.latitude &&
      previous.longitude === current.longitude,
  });
  protected readonly itineraries = signal<{ id: string; title: string }[]>([]);
  protected readonly proposals = signal<EconomicStopProposal[]>([]);
  protected readonly itineraryId = signal('');
  protected readonly detail = signal<ItineraryDetail | null>(null);
  protected readonly segmentOrder = signal('');
  protected readonly segments = computed(() => {
    const detail = this.detail();
    if (!detail?.acceptsEconomicStops) return [];
    const names = new Map(detail.stops.map(({ id, name }) => [id, name]));
    return detail.segments.map((segment) => {
      const departureName = names.get(segment.departureStopId) ?? 'Partenza';
      const arrivalName = names.get(segment.arrivalStopId) ?? 'Arrivo';
      return { ...segment, departureName, arrivalName, label: `${departureName} → ${arrivalName}` };
    });
  });
  protected readonly selectedSegment = computed(() =>
    this.segments().find(({ order }) => String(order) === this.segmentOrder()),
  );
  protected readonly proposedStop = computed(() => {
    const { name, latitude, longitude } = this.formPosition();
    const controls = this.form.controls;
    if (
      !this.selectedSegment() ||
      latitude == null ||
      longitude == null ||
      controls.latitude.invalid ||
      controls.longitude.invalid
    )
      return null;
    return { name: name?.trim() || 'Nuova tappa', latitude, longitude };
  });
  protected readonly loading = signal(false);
  protected readonly loadingDetail = signal(false);
  protected readonly saving = signal(false);
  protected readonly loadError = signal(false);
  protected readonly detailError = signal<string | null>(null);
  protected readonly saveError = signal<string | null>(null);
  protected readonly saved = signal(false);
  protected readonly logoutError = signal(false);
  protected readonly status = proposalStatus;
  protected readonly euros = new Intl.NumberFormat('it-IT', { style: 'currency', currency: 'EUR' });

  constructor() {
    this.detailRequests
      .pipe(
        switchMap((id) =>
          id ? this.api.publicDetail(id).pipe(catchError(() => of(null))) : of(null),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((detail) => {
        this.loadingDetail.set(false);
        this.detail.set(detail);
        if (this.itineraryId() && !detail?.acceptsEconomicStops)
          this.detailError.set('Itinerario non più disponibile per nuove proposte.');
      });
    this.refresh();
  }

  protected refresh(): void {
    if (this.loading()) return;
    this.loading.set(true);
    this.loadError.set(false);
    forkJoin({ itineraries: this.api.openItineraries(), proposals: this.api.operatorProposals() })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.loading.set(false)),
      )
      .subscribe({
        next: ({ itineraries, proposals }) => {
          this.itineraries.set(itineraries);
          this.proposals.set(proposals);
          const selected = this.itineraryId();
          if (selected)
            this.selectItinerary(itineraries.some(({ id }) => id === selected) ? selected : '');
        },
        error: () => this.loadError.set(true),
      });
  }

  protected selectItinerary(id: string): void {
    this.itineraryId.set(id);
    this.detail.set(null);
    this.segmentOrder.set('');
    this.detailError.set(null);
    this.loadingDetail.set(!!id);
    this.detailRequests.next(id);
  }

  protected setPosition(position: MapCoordinates): void {
    if (this.saving() || !this.selectedSegment()) return;
    this.form.patchValue(position);
  }

  protected submit(): void {
    const segment = this.selectedSegment();
    const { name, description, latitude, longitude, price } = this.form.getRawValue();
    if (
      this.saving() ||
      !segment ||
      this.form.invalid ||
      latitude === null ||
      longitude === null ||
      price === null
    )
      return;

    this.saving.set(true);
    this.saved.set(false);
    this.saveError.set(null);
    this.api
      .submitProposal({
        itineraryId: this.itineraryId(),
        departureStopId: segment.departureStopId,
        arrivalStopId: segment.arrivalStopId,
        name: name.trim(),
        description: description.trim(),
        latitude,
        longitude,
        price,
      })
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => this.saving.set(false)),
      )
      .subscribe({
        next: () => {
          this.form.reset();
          this.saved.set(true);
          this.refresh();
        },
        error: (error: HttpErrorResponse) => {
          const fields = error.error?.errors as Record<string, string[]> | undefined;
          this.saveError.set(
            Object.values(fields ?? {})[0]?.[0] ??
              error.error?.detail ??
              'Impossibile inviare la proposta.',
          );
        },
      });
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
