import type { ItineraryTheme } from './itinerary-theme';
import type { DraftStopChange, FixedStop, Segment } from './stops';
import type { EconomicStop, EconomicStopProposal } from './experiences';
import type { ExperiencePackage, PackageChange } from './packages';

// Existing callers can still import the complete itinerary contract from this module.
export type * from './stops';
export * from './experiences';
export * from './packages';
export type * from './operator';

/** Editable fields shared by draft creation, draft updates, and published revisions. */
export interface DraftInput {
  title: string;
  theme: ItineraryTheme;
  description: string;
  geographicArea: string;
}

export type ItineraryStatus = 'pending' | 'confirmed' | 'withdrawn';

export interface PublicationDecision {
  previousStatus: ItineraryStatus;
  status: 'confirmed' | 'withdrawn';
  editorName: string;
  decidedAt: string;
}

export interface ItinerarySummary {
  id: string;
  title: string;
  status: ItineraryStatus;
}

export interface PublishedItinerary extends ItinerarySummary {
  theme: ItineraryTheme | null;
  description: string;
}

export interface CatalogFilters {
  q: string;
  theme: ItineraryTheme | '';
}

export interface RouteReference {
  reference: string;
  expiresAt: string;
}

export interface VisitTime {
  experienceId: string;
  plannedAt: string | null;
}

export interface PlannedVisit extends VisitTime {
  cancellationExpiry: string | null;
  cancellationExpiryUnixMilliseconds?: number;
  cancellationStatus: 'Cancellation still possible' | 'Cancellation deadline expired' | null;
}

/** Anonymous preview. Scheduled times never go into the persistent share request. */
export interface VisitPreview {
  evaluatedAt: string;
  plannedVisits: PlannedVisit[];
}

export interface SharedRouteSummary {
  itinerary: ItineraryDetail;
  selectedExperienceIds: string[];
  unavailableExperiences: string[];
  selectedPackageIds?: string[];
  unavailablePackages?: string[];
  modifiedPackages?: PackageChange[];
  totalPrice?: number;
  expiresAt: string;
}

/** Route details for visitors and owners, with approved variants and owner-scoped proposals. */
export interface ItineraryDetail extends ItinerarySummary {
  theme: ItineraryTheme | null;
  description: string;
  geographicArea: string | null;
  stops: FixedStop[];
  segments: Segment[];
  acceptsEconomicStops: boolean;
  variants?: EconomicStop[];
  packages?: ExperiencePackage[];
  proposals?: EconomicStopProposal[];
  publicationHistory?: PublicationDecision[];
}

export type ParticipationInput = Pick<ItineraryDetail, 'acceptsEconomicStops'>;
export type DraftSubmission = DraftInput & {
  stops: DraftStopChange[];
  participation: ParticipationInput;
};
