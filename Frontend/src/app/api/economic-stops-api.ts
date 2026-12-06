import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import type { Segment, StopPosition } from './itineraries-api';

type EconomicStopSegment = Pick<Segment, 'departureStopId' | 'arrivalStopId'>;

export interface EconomicStopInput extends StopPosition, EconomicStopSegment {
  itineraryId: string;
  price: number;
}

export interface EconomicStop extends StopPosition, EconomicStopSegment {
  id: string;
  price: number;
}

export const proposalStatus = {
  pending: 'In attesa di approvazione',
  approved: 'Approvata',
  rejected: 'Rifiutata',
  obsolete: 'Segmento rimosso',
  removed: 'Rimossa dall’itinerario',
};

export interface EconomicStopProposal {
  stop: EconomicStop;
  itineraryId: string;
  itineraryTitle: string;
  departureName: string;
  arrivalName: string;
  status: keyof typeof proposalStatus;
}

@Injectable({ providedIn: 'root' })
export class EconomicStopsApi {
  private readonly http = inject(HttpClient);
  private readonly path = '/api/economic-stops';

  openItineraries() {
    return this.http.get<{ id: string; title: string }[]>(`${this.path}/open`);
  }

  mine() {
    return this.http.get<EconomicStopProposal[]>(`${this.path}/mine`);
  }

  submit(input: EconomicStopInput) {
    return this.http.post<{ id: string; status: 'pending' }>(this.path, input);
  }

  reviewList(itineraryId: string) {
    return this.http.get<EconomicStopProposal[]>(`${this.path}/itinerary/${itineraryId}`);
  }

  review(itineraryId: string, proposalId: string, approve: boolean) {
    return this.http.put<void>(`${this.path}/itinerary/${itineraryId}/${proposalId}`, { approve });
  }

  remove(itineraryId: string, proposalId: string) {
    return this.http.delete<void>(`${this.path}/itinerary/${itineraryId}/${proposalId}`);
  }
}
