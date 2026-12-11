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
}
