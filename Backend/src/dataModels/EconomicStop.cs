namespace GYI.src.dataModels;

public sealed record EconomicStopInput(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId,
    string Name, string Description, decimal Latitude, decimal Longitude, decimal Price);

public sealed record EconomicStopVariant(Guid Id, Guid DepartureStopId, Guid ArrivalStopId,
    string Name, string Description, decimal Latitude, decimal Longitude, decimal Price);

public sealed record EconomicStopProposal(EconomicStopVariant Stop, Guid ItineraryId, string ItineraryTitle,
    string DepartureName, string ArrivalName, string Status, string OperatorName, string? RejectionReason,
    int Revision, DateTime UpdatedAt);

public sealed record EconomicStopProposalHistoryEntry(EconomicStopVariant Stop, string DepartureName,
    string ArrivalName, string Status, int Revision, DateTime UpdatedAt, string? RejectionReason);

public sealed record OpenItinerary(Guid Id, string Title);

public sealed record ItineraryNotification(Guid Id, Guid ItineraryId, string ItineraryTitle,
    IReadOnlyList<string> MatchingCaps, DateTime CreatedAt, bool Read, bool Open,
    string? ProposalName, string? RejectionReason);

public sealed record OperatorInbox(IReadOnlyList<string> Caps, IReadOnlyList<ItineraryNotification> Notifications,
    bool NotificationsEnabled);
