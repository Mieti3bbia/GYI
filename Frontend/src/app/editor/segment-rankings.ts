import { Component, computed, inject, model, signal } from '@angular/core';
import type { ItineraryDetail, Segment } from '../api/itinerary';
import { ItinerariesApi } from '../api/itineraries-api';
import { bindRequest } from '../api/request';
import { UiIcon } from '../ui/ui-icon';

@Component({
  selector: 'app-segment-rankings',
  imports: [UiIcon],
  templateUrl: './segment-rankings.html',
  styleUrl: './segment-rankings.css',
})
export class SegmentRankings {
  readonly itinerary = model.required<ItineraryDetail>();
  readonly saving = model(false);
  private readonly api = inject(ItinerariesApi);
  private readonly perform = bindRequest(this.saving);
  protected readonly feedback = signal<{ order: number; error?: string } | null>(null);
  protected readonly legs = computed(() => {
    const { stops, segments } = this.itinerary();
    const names = new Map(stops.map((stop) => [stop.id, stop.name]));
    return segments.map((segment) => ({
      segment,
      from: names.get(segment.departureStopId),
      to: names.get(segment.arrivalStopId),
    }));
  });

  protected toggle(segment: Segment): void {
    if (this.saving()) return;
    const itinerary = this.itinerary();
    const enabled = !segment.rankingEnabled;
    this.feedback.set(null);
    this.perform(this.api.setRanking(itinerary.id, segment, enabled), {
      next: () => {
        const segments = itinerary.segments.map((leg) =>
          leg === segment ? { ...leg, rankingEnabled: enabled } : leg,
        );
        this.itinerary.set({ ...itinerary, segments });
        this.feedback.set({ order: segment.order });
      },
      error: ({ status }) =>
        this.feedback.set({
          order: segment.order,
          error:
            status === 404
              ? 'Tratto non disponibile. Riapri l’itinerario.'
              : 'Impossibile salvare la classifica. Riprova.',
        }),
    });
  }
}
