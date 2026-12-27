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
  extends StopPosition, EconomicStopSegment, EconomicStopTiming, ExperiencePricing {
  id: string;
}

export const packageStatus = {
  pending: 'In attesa di approvazione',
  approved: 'Approvato',
  rejected: 'Rifiutato',
  unavailable: 'Da aggiornare',
};

export interface PackageInput {
  name: string;
  price: number;
  experienceIds: string[];
}

export interface ExperiencePackage extends PackageInput, EconomicStopSegment {
  id: string;
  status: keyof typeof packageStatus;
  revision: number;
  itineraryId: string;
  itineraryTitle: string;
  departureName: string;
  arrivalName: string;
  experiences: Pick<EconomicStop, 'id' | 'name' | 'price'>[];
  individualTotal: number;
  operatorName?: string;
  rejectionReason?: string;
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
