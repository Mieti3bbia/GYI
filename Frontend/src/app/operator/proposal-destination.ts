import { computed, inject, signal, type Signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, map, of, Subject, switchMap } from 'rxjs';
import { ItinerariesApi } from '../api/itineraries-api';
import type { EconomicStopProposal, EconomicStopSegment, ItineraryDetail } from '../api/itinerary';
import { findSegment, sameSegment } from '../itineraries';

export type ProposalEdit = Pick<
  EconomicStopProposal,
  | 'stop'
  | 'revision'
  | 'itineraryId'
  | 'itineraryTitle'
  | 'departureName'
  | 'arrivalName'
  | 'rejectionReason'
> & { mode: 'edit' | 'copy' | 'resubmit' };

/** Keeps one itinerary request active and resolves the recorded segment when editing. */
export class ProposalDestination {
  private readonly api = inject(ItinerariesApi);
  private readonly detailRequests = new Subject<{ id: string; segment?: EconomicStopSegment }>();
  readonly itineraryId = signal('');
  readonly loadingDetail = signal(false);
  readonly detailError = signal<string | null>(null);
  readonly detail = signal<ItineraryDetail | null>(null);
  readonly segmentOrder = signal('');
  readonly copying = computed(() => this.editing()?.mode === 'copy');
  readonly resubmitting = computed(() => this.editing()?.mode === 'resubmit');
  readonly segments = computed(() => {
    const detail = this.detail();
    const editing = this.editing();
    if (detail && (detail.acceptsEconomicStops || editing?.mode === 'edit')) {
      const names = new Map(detail.stops.map(({ id, name }) => [id, name]));
      return detail.segments.map((segment) => {
        const departureName = names.get(segment.departureStopId) ?? 'Partenza';
        const arrivalName = names.get(segment.arrivalStopId) ?? 'Arrivo';
        return { ...segment, departureName, arrivalName };
      });
    }

    if (editing?.mode !== 'edit') return [];
    // Use the recorded segment when an existing proposal's public route is unavailable.
    const { stop, departureName, arrivalName } = editing;
    return [
      {
        order: 1,
        departureStopId: stop.departureStopId,
        arrivalStopId: stop.arrivalStopId,
        departureName,
        arrivalName,
      },
    ];
  });
  readonly selectedSegment = computed(() =>
    this.segments().find(({ order }) => String(order) === this.segmentOrder()),
  );
  readonly sameCopySegment = computed(() => {
    const source = this.editing();
    const segment = this.selectedSegment();
    return (
      source?.mode === 'copy' &&
      source.itineraryId === this.itineraryId() &&
      !!segment &&
      sameSegment(source.stop, segment)
    );
  });

  constructor(private readonly editing: Signal<ProposalEdit | null>) {
    this.detailRequests
      .pipe(
        switchMap(({ id, segment }) =>
          (id ? this.api.publicDetail(id).pipe(catchError(() => of(null))) : of(null)).pipe(
            map((detail) => ({ detail, segment })),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe(({ detail, segment }) => {
        this.loadingDetail.set(false);
        this.detail.set(detail);
        const editing = this.editing();
        if (this.resubmitting() && (!detail?.acceptsEconomicStops || !detail.segments.length)) {
          this.detailError.set('L’itinerario non è più disponibile per nuove proposte.');
        } else if (editing && !this.copying()) {
          const current = findSegment(this.segments(), editing.stop);
          this.segmentOrder.set(current ? String(current.order) : '');
        } else if (
          this.itineraryId() &&
          (!detail?.acceptsEconomicStops || !detail.segments.length)
        ) {
          this.detailError.set('Itinerario non più disponibile per nuove proposte.');
        } else if (segment) {
          const current = findSegment(this.segments(), segment);
          if (current) this.segmentOrder.set(String(current.order));
          else this.detailError.set('Il tratto selezionato non è più disponibile.');
        }
      });
  }

  selectItinerary(id: string, segment?: EconomicStopSegment): void {
    this.itineraryId.set(id);
    this.detail.set(null);
    this.segmentOrder.set('');
    this.detailError.set(null);
    this.loadingDetail.set(!!id);
    this.detailRequests.next({ id, segment });
  }
}
