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
  EconomicStopInput,
  EconomicStopProposalHistoryEntry,
  EconomicStopProposal,
  ExperiencePackage,
  PackageInput,
  OperatorInbox,
  ActivityArea,
  Opportunity,
  ItineraryDetail,
  RouteReference,
  SharedRouteSummary,
  ParticipationInput,
  DraftSubmission,
} from './itinerary';

function withCatalogTheme<T extends ItineraryDetail | PublishedItinerary>(item: T): T {
  return { ...item, theme: itineraryTheme(item.theme) };
}

/** Uses the same-origin API so the browser sends its session cookie with reserved requests. */
@Injectable({ providedIn: 'root' })
export class ItinerariesApi {
  private readonly http = inject(HttpClient);
  private readonly path = '/api/itineraries';
  private readonly proposalsPath = '/api/economic-stops';
  private readonly packagesPath = '/api/packages';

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

  share(
    id: string,
    experienceIds: string[],
    packageIds: string[] = [],
  ): Observable<RouteReference> {
    return this.http.post<RouteReference>(`${this.path}/public/${id}/shares`, {
      experienceIds,
      ...(packageIds.length ? { packageIds } : {}),
    });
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

  openItineraries() {
    return this.http.get<Pick<ItinerarySummary, 'id' | 'title'>[]>(`${this.proposalsPath}/open`);
  }

  operatorProposals() {
    return this.http.get<EconomicStopProposal[]>(`${this.proposalsPath}/mine`);
  }

  operatorPackages() {
    return this.http.get<ExperiencePackage[]>(`${this.packagesPath}/mine`);
  }

  savePackage(input: PackageInput, existing?: ExperiencePackage) {
    return existing
      ? this.http.put<void>(`${this.packagesPath}/mine/${existing.id}`, {
          ...input,
          revision: existing.revision,
        })
      : this.http.post<void>(this.packagesPath, input);
  }

  deletePackage(id: string) {
    return this.http.delete<void>(`${this.packagesPath}/mine/${id}`);
  }

  reviewPackage(
    offer: ExperiencePackage,
    decision: { approve: true } | { approve: false; reason: string },
  ) {
    return this.http.put<void>(`${this.packagesPath}/itinerary/${offer.itineraryId}/${offer.id}`, {
      ...decision,
      revision: offer.revision,
    });
  }

  operatorProposalHistory(id: string) {
    return this.http.get<EconomicStopProposalHistoryEntry[]>(
      `${this.proposalsPath}/mine/${id}/history`,
    );
  }

  /** Sends the version read by the operator so the API can reject a concurrent conflicting edit. */
  reviseProposal(id: string, input: EconomicStopInput, revision: number) {
    return this.http.put<void>(`${this.proposalsPath}/mine/${id}`, { ...input, revision });
  }

  /** Sends corrected data as a new proposal linked to the rejected original. */
  resubmitProposal(id: string, input: EconomicStopInput) {
    return this.http.post<{ id: string; status: 'pending' }>(
      `${this.proposalsPath}/mine/${id}/resubmit`,
      input,
    );
  }

  copyProposal(id: string, input: EconomicStopInput) {
    // Omitted fields inherit from the source. Null explicitly clears optional timing.
    return this.http.post<{ id: string; status: 'pending' }>(
      `${this.proposalsPath}/mine/${id}/copy`,
      {
        ...input,
        availability: input.availability ?? null,
        durationMinutes: input.durationMinutes ?? null,
      },
    );
  }

  withdrawProposal(id: string) {
    return this.http.delete<void>(`${this.proposalsPath}/mine/${id}`);
  }

  operatorInbox() {
    return this.http.get<OperatorInbox>(`${this.proposalsPath}/notifications`);
  }

  findOpportunities(area: ActivityArea) {
    return this.http.get<Opportunity[]>(`${this.proposalsPath}/opportunities`, {
      params: { ...area },
    });
  }
  setActivityArea(area: ActivityArea | null) {
    const url = `${this.proposalsPath}/activity-area`;
    return area ? this.http.put<void>(url, area) : this.http.delete<void>(url);
  }

  setActivityCap(cap: string, active: boolean) {
    const url = `${this.proposalsPath}/activity-caps/${encodeURIComponent(cap)}`;
    return active ? this.http.put<void>(url, null) : this.http.delete<void>(url);
  }

  readNotification(id: string) {
    return this.http.put<void>(`${this.proposalsPath}/notifications/${id}/read`, null);
  }

  updateNotificationSettings(notificationsEnabled: boolean) {
    return this.http.put<void>(`${this.proposalsPath}/notifications/settings`, {
      notificationsEnabled,
    });
  }

  submitProposal(input: EconomicStopInput) {
    return this.http.post<{ id: string; status: 'pending' }>(this.proposalsPath, input);
  }

  itineraryProposals(itineraryId: string) {
    return this.http.get<EconomicStopProposal[]>(`${this.proposalsPath}/itinerary/${itineraryId}`);
  }

  /** Sends the version reviewed by the editor and requires a reason in the rejection branch. */
  reviewProposal(
    itineraryId: string,
    proposalId: string,
    decision: { revision: number } & ({ approve: true } | { approve: false; reason: string }),
  ) {
    return this.http.put<void>(
      `${this.proposalsPath}/itinerary/${itineraryId}/${proposalId}`,
      decision,
    );
  }

  removeProposal(itineraryId: string, proposalId: string) {
    return this.http.delete<void>(`${this.proposalsPath}/itinerary/${itineraryId}/${proposalId}`);
  }
}
