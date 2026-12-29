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
  rankingEnabled?: boolean;
}

export type EconomicStopSegment = Pick<Segment, 'departureStopId' | 'arrivalStopId'>;
