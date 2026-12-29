import { computed, inject, signal, type Signal } from '@angular/core';
import { ItinerariesApi } from '../api/itineraries-api';
import type { EconomicStopProposal, EconomicStopSegment, ItineraryDetail } from '../api/itinerary';
import { LatestRequest } from '../api/request';
import { findSegment, sameSegment, segmentLabels } from '../itineraries';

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
  private readonly detailRequest = new LatestRequest();
  readonly itineraryId = signal('');
  readonly loadingDetail = this.detailRequest.busy.asReadonly();
  readonly detailError = signal<string | null>(null);
  readonly detail = signal<ItineraryDetail | null>(null);
  readonly segmentOrder = signal('');
  readonly copying = computed(() => this.editing()?.mode === 'copy');
  readonly resubmitting = computed(() => this.editing()?.mode === 'resubmit');
  readonly segments = computed(() => {
    const detail = this.detail();
    const editing = this.editing();
    if (detail && (detail.acceptsEconomicStops || editing?.mode === 'edit')) {
      return segmentLabels(detail).map(({ segment, from, to }) => ({
        ...segment,
        departureName: from ?? 'Partenza',
        arrivalName: to ?? 'Arrivo',
      }));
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

  constructor(private readonly editing: Signal<ProposalEdit | null>) {}

  selectItinerary(id: string, segment?: EconomicStopSegment): void {
    this.itineraryId.set(id);
    this.detail.set(null);
    this.segmentOrder.set('');
    this.detailError.set(null);
    if (!id) {
      this.detailRequest.cancel();
      this.resolveSegment(segment);
      return;
    }

    this.detailRequest.start(this.api.publicDetail(id), {
      next: (detail) => {
        this.detail.set(detail);
        this.resolveSegment(segment);
      },
      error: () => this.resolveSegment(segment),
    });
  }

  /** Edits can use a recorded segment. New submissions require an open, current route. */
  private resolveSegment(requested?: EconomicStopSegment): void {
    const detail = this.detail();
    const available = detail?.acceptsEconomicStops && detail.segments.length > 0;
    const editing = this.editing();
    if (this.resubmitting() && !available) {
      this.detailError.set('L’itinerario non è più disponibile per nuove proposte.');
    } else if (editing && !this.copying()) {
      const current = findSegment(this.segments(), editing.stop);
      this.segmentOrder.set(current ? String(current.order) : '');
    } else if (this.itineraryId() && !available) {
      this.detailError.set('Itinerario non più disponibile per nuove proposte.');
    } else if (requested) {
      const current = findSegment(this.segments(), requested);
      if (current) this.segmentOrder.set(String(current.order));
      else this.detailError.set('Il tratto selezionato non è più disponibile.');
    }
  }
}
