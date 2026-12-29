import type { EconomicStop } from './experiences';
import type { RatingSummary } from './ratings';
import type { EconomicStopSegment } from './stops';

export const packageStatus = {
  pending: 'In attesa di approvazione',
  approved: 'Approvato',
  rejected: 'Rifiutato',
  unavailable: 'Da aggiornare',
  archived: 'Archiviato',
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
  experiences: Pick<
    EconomicStop,
    'id' | 'name' | 'price' | 'cancellationDeadlineHours' | 'position' | keyof RatingSummary
  >[];
  individualTotal: number;
  operatorName?: string;
  rejectionReason?: string;
  activeVersion?: ExperiencePackage;
}

export interface PackageHistoryEntry {
  package: ExperiencePackage;
  authorId: string;
  authorName: string;
  createdAt: string;
  outcome: keyof typeof packageStatus;
  reviewedBy?: string;
  reviewedAt?: string;
  archivedAt?: string;
  deletedAt?: string;
}

export interface PackageChange {
  id: string;
  name: string;
  previousRevision: number;
  revision: number;
  previousPrice: number;
  newPrice: number;
}
