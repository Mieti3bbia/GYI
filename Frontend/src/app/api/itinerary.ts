import type { ItineraryTheme } from './itinerary-theme';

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

export interface SharedRouteSummary {
  itinerary: ItineraryDetail;
  selectedExperienceIds: string[];
  unavailableExperiences: string[];
  selectedPackageIds?: string[];
  unavailablePackages?: string[];
  totalPrice?: number;
  expiresAt: string;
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

export type EconomicStopSegment = Pick<Segment, 'departureStopId' | 'arrivalStopId'>;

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

export interface ActivityArea {
  latitude: number;
  longitude: number;
  radiusKm: number;
}

export interface OpportunitySegment extends EconomicStopSegment {
  departureName: string;
  arrivalName: string;
  departureLat: number;
  departureLon: number;
  arrivalLat: number;
  arrivalLon: number;
  distanceKm: number;
}
export interface Opportunity {
  id: string;
  title: string;
  segments: OpportunitySegment[];
}

/** A local opportunity or an editorial decision on a specific proposal. */
export interface ItineraryNotification {
  id: string;
  itineraryId: string;
  itineraryTitle: string;
  matchingCaps: string[];
  matchedArea?: boolean;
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
  area?: ActivityArea | null;
  caps: string[];
  notifications: ItineraryNotification[];
  notificationsEnabled: boolean;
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
