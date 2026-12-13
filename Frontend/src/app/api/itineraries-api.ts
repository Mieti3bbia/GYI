import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';

/** Editable text fields shared by draft creation, draft updates, and published revisions. */
export interface DraftInput {
  title: string;
  theme: string;
  description: string;
  geographicArea: string;
}

export type ItineraryStatus = 'pending' | 'confirmed';

export interface ItinerarySummary {
  id: string;
  title: string;
  status: ItineraryStatus;
}

/** Stop data returned by the API, including optional metadata on historical records. */
export interface FixedStop {
  id: string;
  name: string;
  description: string;
  latitude: number;
  longitude: number;
  cap: string | null;
  price: number;
  municipality: string | null;
  province: string | null;
  sourceUrl: string | null;
  coverImageUrl?: string | null;
}

export interface CatalogStop extends FixedStop {
  canAddToItinerary: boolean;
}

export type StopPosition = Pick<FixedStop, 'name' | 'description' | 'latitude' | 'longitude'>;

/** Validated metadata submitted when creating or replacing a stop's details. */
export interface StopDetails extends StopPosition {
  cap: string;
  price: number;
  municipality: string;
  province: string;
  sourceUrl: string | null;
  coverImageUrl: string | null;
}

/** A selected stop reference or the inline details to save as part of the itinerary. */
export interface DraftStopChange {
  stopId?: string | null;
  details?: StopDetails;
}

export interface Segment {
  order: number;
  departureStopId: string;
  arrivalStopId: string;
}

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
  withdrawn: 'Ritirata',
};

/** A recorded experience state. A content revision can appear in several moderation states. */
export interface EconomicStopProposalHistoryEntry {
  stop: EconomicStop;
  departureName: string;
  arrivalName: string;
  status: keyof typeof proposalStatus;
  rejectionReason?: string | null;
  revision: number;
  updatedAt: string;
}

export interface EconomicStopProposal extends EconomicStopProposalHistoryEntry {
  itineraryId: string;
  itineraryTitle: string;
  operatorName: string;
  resubmittedFromId?: string | null;
}

/** A CAP-matched opportunity or an editorial decision on a specific proposal. */
export interface ItineraryNotification {
  id: string;
  itineraryId: string;
  itineraryTitle: string;
  matchingCaps: string[];
  createdAt: string;
  read: boolean;
  open: boolean;
  proposalName?: string | null;
  rejectionReason?: string | null;
  proposalId?: string | null;
  outcome?: 'approved' | 'rejected' | null;
  departureName?: string | null;
  arrivalName?: string | null;
}

export interface OperatorInbox {
  caps: string[];
  notifications: ItineraryNotification[];
  notificationsEnabled: boolean;
}

/** Route details for visitors and owners, with approved variants and owner-scoped proposals. */
export interface ItineraryDetail extends ItinerarySummary {
  theme: string | null;
  description: string;
  geographicArea: string | null;
  stops: FixedStop[];
  segments: Segment[];
  acceptsEconomicStops: boolean;
  variants?: EconomicStop[];
  proposals?: EconomicStopProposal[];
}

export type ParticipationInput = Pick<ItineraryDetail, 'acceptsEconomicStops'>;
type DraftSubmission = DraftInput & { stops: DraftStopChange[]; participation: ParticipationInput };

/** Uses the same-origin API so the browser sends its session cookie with reserved requests. */
@Injectable({ providedIn: 'root' })
export class ItinerariesApi {
  private readonly http = inject(HttpClient);
  private readonly path = '/api/itineraries';
  private readonly proposalsPath = '/api/economic-stops';

  mine(): Observable<ItinerarySummary[]> {
    return this.http.get<ItinerarySummary[]>(`${this.path}/mine`);
  }

  detail(id: string): Observable<ItineraryDetail> {
    return this.http.get<ItineraryDetail>(`${this.path}/${id}`);
  }

  deleteItinerary(id: string): Observable<void> {
    return this.http.delete<void>(`${this.path}/${id}`);
  }

  publicItineraries(): Observable<ItinerarySummary[]> {
    return this.http.get<ItinerarySummary[]>(`${this.path}/public`);
  }

  publicDetail(id: string): Observable<ItineraryDetail> {
    return this.http.get<ItineraryDetail>(`${this.path}/public/${id}`);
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

  update(id: string, input: DraftSubmission): Observable<void> {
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

  openItineraries() {
    return this.http.get<Pick<ItinerarySummary, 'id' | 'title'>[]>(`${this.proposalsPath}/open`);
  }

  operatorProposals() {
    return this.http.get<EconomicStopProposal[]>(`${this.proposalsPath}/mine`);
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

  withdrawProposal(id: string) {
    return this.http.delete<void>(`${this.proposalsPath}/mine/${id}`);
  }

  operatorInbox() {
    return this.http.get<OperatorInbox>(`${this.proposalsPath}/notifications`);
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
