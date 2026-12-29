import { inject, signal } from '@angular/core';
import { of, switchMap, timer } from 'rxjs';
import type { CatalogFilters, PublishedItinerary } from '../api/itinerary';
import { ItinerariesApi } from '../api/itineraries-api';
import { LatestRequest } from '../api/request';
import type { VisitPlan } from './visit-plan';

/** Catalog searches and route details are independently cancellable. */
export class PublicCatalog {
  private readonly api = inject(ItinerariesApi);
  private readonly availability = new LatestRequest();
  private readonly detailRequest = new LatestRequest();
  private readonly searchRequest = new LatestRequest();
  readonly itineraries = signal<PublishedItinerary[]>([]);
  readonly selectedId = signal('');
  readonly loadingCatalog = this.searchRequest.busy.asReadonly();
  readonly catalogError = signal(false);
  readonly loadingDetail = this.detailRequest.busy.asReadonly();
  readonly detailError = signal(false);
  readonly availabilityError = signal(false);

  constructor(
    private readonly plan: VisitPlan,
    private readonly resetSelection: () => void,
  ) {}

  search(filters: CatalogFilters = { q: '', theme: '' }): void {
    this.catalogError.set(false);
    // Replacing the subscription cancels both the debounce and any previous HTTP request.
    const delay = filters.q.trim() ? timer(220) : of(0);
    this.searchRequest.start(delay.pipe(switchMap(() => this.api.publicItineraries(filters))), {
      next: (items) => this.showCatalog(items),
      error: () => this.showCatalog(null),
    });
  }

  private showCatalog(items: PublishedItinerary[] | null): void {
    this.catalogError.set(items === null);
    const confirmed = items?.filter((item) => item.status === 'confirmed') ?? [];
    this.itineraries.set(confirmed);
    if (confirmed.length && !confirmed.some((item) => item.id === this.selectedId())) {
      this.select(confirmed[0].id);
    }
  }

  /** Resets the visitor's optional selections and map focus for the newly selected route. */
  select(id: string, retry = false): void {
    if ((!retry && id === this.selectedId()) || !this.itineraries().some((item) => item.id === id))
      return;
    this.selectedId.set(id);
    this.availability.cancel();
    this.availabilityError.set(false);
    this.plan.reset();
    this.resetSelection();
    this.detailError.set(false);
    this.detailRequest.start(this.api.publicDetail(id), {
      next: (detail) => {
        const confirmed = detail?.status === 'confirmed';
        this.detailError.set(!confirmed);
        this.plan.itinerary.set(confirmed ? detail : null);
      },
      error: () => this.detailError.set(true),
    });
  }

  readonly checkingAvailability = this.availability.busy.asReadonly();

  /** A summary opened during a background check always requests a fresh snapshot. */
  refreshAvailability(checked: (changed: boolean) => void): void {
    this.availability.start(this.api.publicDetail(this.selectedId()), {
      next: (detail) => {
        this.availabilityError.set(false);
        checked(this.plan.refresh(detail));
      },
      error: (error) => {
        if (error.status === 404 || error.status === 410) {
          this.plan.reset();
          this.detailError.set(true);
        } else this.availabilityError.set(this.plan.experienceCount() > 0);
      },
    });
  }
}
