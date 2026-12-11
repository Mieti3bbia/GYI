import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export interface DraftInput {
  title: string;
  theme: string;
  description: string;
  geographicArea: string;
}

export interface DraftSummary {
  id: string;
  title: string;
  status: 'pending';
}

export interface DraftDetail extends DraftSummary {
  theme: string | null;
  description: string;
  geographicArea: string | null;
}

export interface StopInput {
  name: string;
  description: string;
  latitude: number;
  longitude: number;
}

export interface FixedStop extends StopInput {
  id: string;
}

@Injectable({ providedIn: 'root' })
export class ItinerariesApi {
  private readonly http = inject(HttpClient);
  private readonly path = '/api/itineraries';

  mine() {
    return this.http.get<DraftSummary[]>(`${this.path}/mine`);
  }

  detail(id: string) {
    return this.http.get<DraftDetail>(`${this.path}/${id}`);
  }

  create(input: DraftInput) {
    return this.http.post<DraftSummary>(this.path, input);
  }

  stops(itineraryId: string) {
    return this.http.get<FixedStop[]>(`${this.path}/${itineraryId}/stops`);
  }

  createStop(itineraryId: string, input: StopInput) {
    return this.http.post<FixedStop>(`${this.path}/${itineraryId}/stops`, input);
  }

  updateStop(itineraryId: string, stopId: string, input: StopInput) {
    return this.http.put<FixedStop>(`${this.path}/${itineraryId}/stops/${stopId}`, input);
  }
}
