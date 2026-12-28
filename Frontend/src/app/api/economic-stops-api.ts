import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import type {
  EconomicStopInput,
  EconomicStopProposalHistoryEntry,
  EconomicStopProposal,
  ReviewDecision,
} from './experiences';
import type { ItinerarySummary } from './itinerary';
import type { ActivityArea, OperatorInbox, Opportunity } from './operator';

/** Open routes, operator proposals, editor decisions and the operator inbox. */
@Injectable({ providedIn: 'root' })
export class EconomicStopsApi {
  private readonly http = inject(HttpClient);
  private readonly path = '/api/economic-stops';

  openItineraries() {
    return this.http.get<Pick<ItinerarySummary, 'id' | 'title'>[]>(`${this.path}/open`);
  }

  operatorProposals() {
    return this.http.get<EconomicStopProposal[]>(`${this.path}/mine`);
  }

  operatorProposalHistory(id: string) {
    return this.http.get<EconomicStopProposalHistoryEntry[]>(`${this.path}/mine/${id}/history`);
  }

  /** Sends the version read by the operator so the API can reject a concurrent conflicting edit. */
  reviseProposal(id: string, input: EconomicStopInput, revision: number) {
    return this.http.put<void>(`${this.path}/mine/${id}`, { ...input, revision });
  }

  setCancellationDeadline(id: string, cancellationDeadlineHours: number | null) {
    return this.http.put<void>(`${this.path}/mine/${id}/cancellation-deadline`, {
      cancellationDeadlineHours,
    });
  }

  /** Sends corrected data as a new proposal linked to the rejected original. */
  resubmitProposal(id: string, input: EconomicStopInput) {
    return this.http.post<{ id: string; status: 'pending' }>(
      `${this.path}/mine/${id}/resubmit`,
      input,
    );
  }

  copyProposal(id: string, input: EconomicStopInput) {
    // Omitted fields inherit from the source. Null explicitly clears optional timing.
    return this.http.post<{ id: string; status: 'pending' }>(`${this.path}/mine/${id}/copy`, {
      ...input,
      availability: input.availability ?? null,
      durationMinutes: input.durationMinutes ?? null,
    });
  }

  withdrawProposal(id: string) {
    return this.http.delete<void>(`${this.path}/mine/${id}`);
  }

  submitProposal(input: EconomicStopInput) {
    return this.http.post<{ id: string; status: 'pending' }>(this.path, input);
  }

  itineraryProposals(itineraryId: string) {
    return this.http.get<EconomicStopProposal[]>(`${this.path}/itinerary/${itineraryId}`);
  }

  /** Sends the version reviewed by the editor and requires a reason in the rejection branch. */
  reviewProposal(
    itineraryId: string,
    proposalId: string,
    decision: { revision: number } & ReviewDecision,
  ) {
    return this.http.put<void>(`${this.path}/itinerary/${itineraryId}/${proposalId}`, decision);
  }

  removeProposal(itineraryId: string, proposalId: string) {
    return this.http.delete<void>(`${this.path}/itinerary/${itineraryId}/${proposalId}`);
  }

  operatorInbox() {
    return this.http.get<OperatorInbox>(`${this.path}/notifications`);
  }

  findOpportunities(area: ActivityArea) {
    return this.http.get<Opportunity[]>(`${this.path}/opportunities`, {
      params: { ...area },
    });
  }

  setActivityArea(area: ActivityArea | null) {
    const url = `${this.path}/activity-area`;
    return area ? this.http.put<void>(url, area) : this.http.delete<void>(url);
  }

  setActivityCap(cap: string, active: boolean) {
    const url = `${this.path}/activity-caps/${encodeURIComponent(cap)}`;
    return active ? this.http.put<void>(url, null) : this.http.delete<void>(url);
  }

  readNotification(id: string) {
    return this.http.put<void>(`${this.path}/notifications/${id}/read`, null);
  }

  updateNotificationSettings(notificationsEnabled: boolean) {
    return this.http.put<void>(`${this.path}/notifications/settings`, {
      notificationsEnabled,
    });
  }
}
