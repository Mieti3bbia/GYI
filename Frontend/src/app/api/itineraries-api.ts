import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, type Observable } from 'rxjs';
import { itineraryTheme } from './itinerary-theme';
import type {
  DraftInput,
  PublishedItinerary,
  CatalogFilters,
  ItinerarySummary,
  CatalogStop,
  StopDetails,
  DraftStopChange,
  ItineraryDetail,
  RouteReference,
  SharedRouteSummary,
  VisitPreview,
  VisitTime,
  ParticipationInput,
  DraftSubmission,
} from './itinerary';

function withCatalogTheme<T extends ItineraryDetail | PublishedItinerary>(item: T): T {
  return { ...item, theme: itineraryTheme(item.theme) };
}

// Explicitly whitelist fields that may also be sent to the persistent share endpoint.
function publicSelection(
  experienceIds: string[],
  packageIds: string[],
  packageRevisions: number[],
) {
  return {
    experienceIds,
    ...(packageIds.length ? { packageIds } : {}),
    ...(packageRevisions.length ? { packageRevisions } : {}),
  };
}

/** Uses the same-origin API so the browser sends its session cookie with reserved requests. */
@Injectable({ providedIn: 'root' })
export class ItinerariesApi {
  private readonly http = inject(HttpClient);
  private readonly path = '/api/itineraries';

  mine(): Observable<ItinerarySummary[]> {
    return this.http.get<ItinerarySummary[]>(`${this.path}/mine`);
  }

  detail(id: string): Observable<ItineraryDetail> {
    return this.http.get<ItineraryDetail>(`${this.path}/${id}`).pipe(map(withCatalogTheme));
  }

  deleteItinerary(id: string): Observable<void> {
    return this.http.delete<void>(`${this.path}/${id}`);
  }

  publicItineraries({ q, theme }: CatalogFilters): Observable<PublishedItinerary[]> {
    const params: Record<string, string> = {};
    if (q.trim()) params['q'] = q.trim();
    if (theme) params['theme'] = theme;
    return this.http
      .get<PublishedItinerary[]>(`${this.path}/public`, { params })
      .pipe(map((items) => items.map(withCatalogTheme)));
  }

  publicDetail(id: string): Observable<ItineraryDetail> {
    return this.http.get<ItineraryDetail>(`${this.path}/public/${id}`).pipe(map(withCatalogTheme));
  }

  preview(
    id: string,
    selection: { experienceIds: string[]; packageIds: string[]; originalRevisions: number[] },
    plannedVisits: VisitTime[],
  ): Observable<VisitPreview> {
    const { experienceIds, packageIds, originalRevisions } = selection;
    return this.http.post<VisitPreview>(`${this.path}/public/${id}/summary`, {
      ...publicSelection(experienceIds, packageIds, originalRevisions),
      plannedVisits,
    });
  }

  share(
    id: string,
    experienceIds: string[],
    packageIds: string[] = [],
    packageRevisions: number[] = [],
  ): Observable<RouteReference> {
    return this.http.post<RouteReference>(
      `${this.path}/public/${id}/shares`,
      publicSelection(experienceIds, packageIds, packageRevisions),
    );
  }

  sharedSummary(reference: string): Observable<SharedRouteSummary> {
    return this.http.get<SharedRouteSummary>(
      `${this.path}/shared/${encodeURIComponent(reference)}`,
    );
  }

  stops(): Observable<CatalogStop[]> {
    return this.http.get<CatalogStop[]>('/api/stops');
  }

  createStop(details: StopDetails): Observable<CatalogStop> {
    return this.http.post<CatalogStop>('/api/stops', details);
  }

  /** Saves a new draft and lets the server verify the source of a prefilled copy. */
  create(input: DraftSubmission & { sourceItineraryId?: string }): Observable<ItinerarySummary> {
    return this.http.post<ItinerarySummary>(this.path, input);
  }

  update(id: string, input: DraftSubmission & { expectedStatus?: 'withdrawn' }): Observable<void> {
    return this.http.put<void>(`${this.path}/${id}`, input);
  }

  /** Applies a published route revision while letting the API preserve unchanged editorial fields. */
  proposeRevision(
    id: string,
    stops: DraftStopChange[],
    participation: ParticipationInput,
    fields?: DraftInput,
  ): Observable<void> {
    return this.http.put<void>(`${this.path}/${id}/revision`, {
      stops,
      participation,
      ...(fields ? { fields } : {}),
    });
  }

  confirm(id: string): Observable<void> {
    return this.http.put<void>(`${this.path}/${id}/confirm`, null);
  }

  withdrawItinerary(id: string): Observable<void> {
    return this.http.put<void>(`${this.path}/${id}/withdraw`, null);
  }

  republishItinerary(id: string): Observable<void> {
    return this.http.put<void>(`${this.path}/${id}/republish`, null);
  }
}
