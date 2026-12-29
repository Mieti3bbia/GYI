import type { RatingSummary } from './ratings';
import type { EconomicStopSegment, StopPosition } from './stops';

export type ReviewDecision = { approve: true } | { approve: false; reason: string };

/** Weekly availability, with Monday = 1, Sunday = 7 and times in HH:mm format. */
export interface EconomicStopTimeRange {
  day: number;
  start: string;
  end: string;
}

export interface EconomicStopTiming {
  availability?: EconomicStopTimeRange[] | null;
  durationMinutes?: number | null;
  /** Null allows cancellation at any time. Zero allows it up to the start. */
  cancellationDeadlineHours?: number | null;
}

export interface ExperiencePricing {
  pricingType: 'Free' | 'Paid';
  price: number;
}

export interface EconomicStopInput
  extends StopPosition, EconomicStopSegment, EconomicStopTiming, ExperiencePricing {
  itineraryId: string;
}

export interface EconomicStop
  extends
    StopPosition,
    EconomicStopSegment,
    EconomicStopTiming,
    ExperiencePricing,
    Partial<RatingSummary> {
  id: string;
  /** One-based position in the segment ranking, independent of the visitor's order. */
  position?: number | null;
}

/** Reuse the current object for unchanged scores, without copying private rating details into a route. */
export function withRating(
  stop: EconomicStop,
  { averageScore, ratingCount }: Partial<RatingSummary>,
): EconomicStop {
  return stop.averageScore === averageScore && stop.ratingCount === ratingCount
    ? stop
    : { ...stop, averageScore, ratingCount };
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
  copiedFromId?: string | null;
  copiedAt?: string | null;
}
