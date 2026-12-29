import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export interface RatingSummary {
  averageScore: number | null;
  ratingCount: number;
}

export type RatingUpdate = RatingSummary & { id: string };

export interface RatingComment {
  score: number;
  comment: string;
  updatedAt: string;
  // Only the itinerary's editor receives moderation details.
  commentId?: string;
  hiddenReason?: string;
}

export interface Ratings extends RatingSummary {
  mine: { score: number; comment: string | null; commentHidden: boolean } | null;
  comments: RatingComment[];
}

/** The server identifies the anonymous session. No account or visit data is sent with a vote. */
@Injectable({ providedIn: 'root' })
export class RatingsApi {
  private readonly http = inject(HttpClient);

  private path(id: string, itineraryId?: string) {
    const scope = itineraryId ? 'itinerary/' + itineraryId + '/' : '';
    return '/api/economic-stops/' + scope + id + '/ratings';
  }

  get(id: string, itineraryId?: string) {
    return this.http.get<Ratings>(this.path(id, itineraryId));
  }

  rate(id: string, score: number, comment: string | null) {
    return this.http.put<void>(this.path(id) + '/mine', { score, comment });
  }

  remove(id: string) {
    return this.http.delete<void>(this.path(id) + '/mine');
  }

  hide(itineraryId: string, id: string, commentId: string, reason: string) {
    return this.http.put<void>(this.path(id, itineraryId) + '/' + commentId + '/hide', { reason });
  }
}
