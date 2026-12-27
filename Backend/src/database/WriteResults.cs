namespace FYI.Managers.Database;

/// <summary>Outcomes the itinerary store returns for the controller to translate into HTTP responses.</summary>
public enum ItineraryWriteResult
{
    /// <summary>The operation succeeded.</summary>
    Saved,
    /// <summary>Another itinerary has the same title and ordered stops.</summary>
    DuplicateItinerary,
    /// <summary>The itinerary is absent or outside the operation's owner and state scope.</summary>
    NotFound,
    /// <summary>One or more selected stops are missing or ineligible for the itinerary.</summary>
    UnavailableStops,
    /// <summary>The selection repeats IDs or equivalent stop details.</summary>
    DuplicateStops,
    /// <summary>The itinerary lacks enough distinct stops or the editorial fields required to publish.</summary>
    IncompleteItinerary,
    /// <summary>A revision or withdrawal requires a published itinerary.</summary>
    NotPublished,
    /// <summary>Republication requires an explicitly withdrawn itinerary.</summary>
    NotWithdrawn,
    /// <summary>The revision is empty or tries to replace the details of an existing stop inline.</summary>
    InvalidRevision,
    /// <summary>Another database record prevents the itinerary or its private stops from being deleted.</summary>
    HasDependencies
}

/// <summary>Persistence outcomes for economic stop submission, revision, and review.</summary>
/// <remarks>
/// <c>Closed</c> indicates a route that cannot accept the operation. <c>InvalidSegment</c> identifies
/// an unavailable directed leg. <c>Changed</c> rejects a stale or ineligible proposal state and
/// <c>Unchanged</c> identifies a revision with identical details. Resubmission can also fail
/// when the source's status or a previous resubmission makes it ineligible.
/// </remarks>
public enum ProposalWriteResult
{
    Saved,
    NotFound,
    Closed,
    InvalidSegment,
    Changed,
    Unchanged,
    NotRejected,
    AlreadyResubmitted,
    SameSegment,
    InvalidInput
}
