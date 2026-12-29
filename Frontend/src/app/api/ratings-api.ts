import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import type { Ratings } from './ratings';

export type * from './ratings';

/** The server identifies the anonymous session. No account or visit data is sent with a vote. */
@Injectable({ providedIn: 'root' })
export class RatingsApi {
  private readonly http = inject(HttpClient);

  private path(id: string, itineraryId?: string) {
    const scope = itineraryId ? `itinerary/${itineraryId}/` : '';
    return `/api/economic-stops/${scope}${id}/ratings`;
  }

  get(id: string, itineraryId?: string) {
    return this.http.get<Ratings>(this.path(id, itineraryId));
  }

  rate(id: string, score: number, comment: string | null) {
    return this.http.put<void>(`${this.path(id)}/mine`, { score, comment });
  }

  remove(id: string) {
    return this.http.delete<void>(`${this.path(id)}/mine`);
  }

  hide(itineraryId: string, id: string, commentId: string, reason: string) {
    return this.http.put<void>(`${this.path(id, itineraryId)}/${commentId}/hide`, { reason });
  }
}
