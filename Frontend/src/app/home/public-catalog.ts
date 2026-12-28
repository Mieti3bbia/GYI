import { DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, of, Subject, switchMap, timer, type Subscription } from 'rxjs';
import type { CatalogFilters, PublishedItinerary } from '../api/itinerary';
import { ItinerariesApi } from '../api/itineraries-api';
import type { VisitPlan } from './visit-plan';

/** Catalog searches and route details are independently cancellable. */
export class PublicCatalog {
  private readonly api = inject(ItinerariesApi);
  private readonly destroyRef = inject(DestroyRef);
  private availability?: Subscription;
  private readonly detailRequests = new Subject<string>();
  private readonly searches = new Subject<CatalogFilters>();
  readonly itineraries = signal<PublishedItinerary[]>([]);
  readonly selectedId = signal('');
  readonly loadingCatalog = signal(false);
  readonly catalogError = signal(false);
  readonly loadingDetail = signal(false);
  readonly detailError = signal(false);
  readonly availabilityError = signal(false);

  constructor(
    private readonly plan: VisitPlan,
    private readonly resetSelection: () => void,
  ) {
    this.detailRequests
      .pipe(
        switchMap((id) => this.api.publicDetail(id).pipe(catchError(() => of(null)))),
        takeUntilDestroyed(),
      )
      .subscribe((detail) => {
        const confirmed = detail?.status === 'confirmed';
        this.loadingDetail.set(false);
        this.detailError.set(!confirmed);
        this.plan.itinerary.set(confirmed ? detail : null);
      });

    // Cancel both the debounce and any previous HTTP request as soon as a filter changes.
    this.searches
      .pipe(
        switchMap((filters) =>
          (filters.q.trim() ? timer(220) : of(0)).pipe(
            switchMap(() => this.api.publicItineraries(filters)),
            catchError(() => of(null)),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((items) => {
        this.loadingCatalog.set(false);
        this.catalogError.set(items === null);
        const confirmed = items?.filter((item) => item.status === 'confirmed') ?? [];
        this.itineraries.set(confirmed);
        if (confirmed.length && !confirmed.some((item) => item.id === this.selectedId())) {
          this.select(confirmed[0].id);
        }
      });
  }

  search(filters: CatalogFilters = { q: '', theme: '' }): void {
    this.catalogError.set(false);
    this.loadingCatalog.set(true);
    this.searches.next(filters);
  }

  /** Resets the visitor's optional selections and map focus for the newly selected route. */
  select(id: string, retry = false): void {
    if ((!retry && id === this.selectedId()) || !this.itineraries().some((item) => item.id === id))
      return;
    this.selectedId.set(id);
    this.availability?.unsubscribe();
    this.availabilityError.set(false);
    this.plan.reset();
    this.resetSelection();
    this.detailError.set(false);
    this.loadingDetail.set(true);
    this.detailRequests.next(id);
  }

  get checkingPackages(): boolean {
    return !!this.availability && !this.availability.closed;
  }

  /** A summary opened during a background check always requests a fresh snapshot. */
  refreshPackages(checked: (changed: boolean) => void): void {
    this.availability?.unsubscribe();
    this.availability = this.api
      .publicDetail(this.selectedId())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (detail) => {
          this.availabilityError.set(false);
          checked(this.plan.refresh(detail));
        },
        error: (error) => {
          if (error.status === 404 || error.status === 410) {
            this.plan.reset();
            this.detailError.set(true);
          } else this.availabilityError.set(this.plan.selectedPackages().length > 0);
        },
      });
  }
}
