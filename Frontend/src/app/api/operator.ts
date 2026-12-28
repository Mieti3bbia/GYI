import type { EconomicStopSegment } from './stops';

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
  packageId?: string | null;
  packageRevision?: number | null;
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
