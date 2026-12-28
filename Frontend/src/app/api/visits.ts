/** Both preview and sharing identify a visit by the same ordered selection. */
export interface VisitSelection {
  experienceIds: string[];
  packageIds: string[];
  originalRevisions: number[];
}

/** Dates are sent to the transient preview only. */
export interface VisitTime {
  experienceId: string;
  plannedAt: string | null;
}

export const cancellationStatus = {
  possible: 'Cancellation still possible',
  expired: 'Cancellation deadline expired',
} as const;

export interface PlannedVisit extends VisitTime {
  cancellationExpiry: string | null;
  cancellationExpiryUnixMilliseconds?: number;
  cancellationStatus: (typeof cancellationStatus)[keyof typeof cancellationStatus] | null;
}

export interface VisitPreview {
  evaluatedAt: string;
  plannedVisits: PlannedVisit[];
}
