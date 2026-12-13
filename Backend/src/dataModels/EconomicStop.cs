using System.Text.Json.Serialization;

namespace GYI.src.dataModels;

/// <summary>Validated experience details passed to the store for a submission or revision.</summary>
/// <param name="ItineraryId">The itinerary receiving the proposal.</param>
/// <param name="DepartureStopId">The first fixed stop on the selected segment.</param>
/// <param name="ArrivalStopId">The next fixed stop in visit order.</param>
/// <param name="Name">The trimmed experience name.</param>
/// <param name="Description">The trimmed description.</param>
/// <param name="Latitude">The validated north-south coordinate.</param>
/// <param name="Longitude">The validated east-west coordinate.</param>
/// <param name="Price">The nonnegative price per person in euros.</param>
public sealed record EconomicStopInput(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId,
    string Name, string Description, decimal Latitude, decimal Longitude, decimal Price);

/// <summary>Experience details shared between proposal views and the public optional route choices.</summary>
/// <param name="Id">The proposal ID identifying the experience.</param>
/// <param name="DepartureStopId">The segment's departure stop ID.</param>
/// <param name="ArrivalStopId">The segment's arrival stop ID.</param>
/// <param name="Name">The experience name.</param>
/// <param name="Description">The description shown to the visitor after approval.</param>
/// <param name="Latitude">The map latitude.</param>
/// <param name="Longitude">The map longitude.</param>
/// <param name="Price">The price per person in euros. Zero represents a free experience.</param>
public sealed record EconomicStopVariant(Guid Id, Guid DepartureStopId, Guid ArrivalStopId,
    string Name, string Description, decimal Latitude, decimal Longitude, decimal Price);

/// <summary>A proposal in an operator or editor view, including its current moderation state.</summary>
/// <param name="Stop">The proposed experience and segment IDs.</param>
/// <param name="ItineraryId">The itinerary ID.</param>
/// <param name="ItineraryTitle">The itinerary's current title.</param>
/// <param name="DepartureName">The recorded departure stop name.</param>
/// <param name="ArrivalName">The recorded arrival stop name.</param>
/// <param name="Status">The stored moderation or lifecycle state.</param>
/// <param name="OperatorName">The submitting operator's display name.</param>
/// <param name="RejectionReason">The editor's message when rejected.</param>
/// <param name="Revision">The content version used when editing or reviewing the proposal.</param>
/// <param name="UpdatedAt">When the latest change was persisted.</param>
/// <param name="ResubmittedFromId">The rejected parent proposal for a resubmission.</param>
public sealed record EconomicStopProposal(EconomicStopVariant Stop, Guid ItineraryId, string ItineraryTitle,
    string DepartureName, string ArrivalName, string Status, string OperatorName, string? RejectionReason,
    int Revision, DateTime UpdatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ResubmittedFromId = null);

/// <summary>A historical or current state of a proposal as displayed in the operator's history.</summary>
/// <param name="Stop">The experience data recorded for this entry.</param>
/// <param name="DepartureName">The departure name recorded at this point in the proposal's history.</param>
/// <param name="ArrivalName">The arrival name recorded at this point in the proposal's history.</param>
/// <param name="Status">The state at the recorded time.</param>
/// <param name="Revision">The content version. Several state changes can share a revision.</param>
/// <param name="UpdatedAt">When this state was recorded as the current version.</param>
/// <param name="RejectionReason">The rejection message for this state, when applicable.</param>
public sealed record EconomicStopProposalHistoryEntry(EconomicStopVariant Stop, string DepartureName,
    string ArrivalName, string Status, int Revision, DateTime UpdatedAt, string? RejectionReason);

/// <summary>An eligible itinerary listed in the operator's proposal form.</summary>
/// <param name="Id">The itinerary ID used to request the route details.</param>
/// <param name="Title">The title shown in the selector.</param>
public sealed record OpenItinerary(Guid Id, string Title);

/// <summary>Operator search circle in geographic degrees and kilometres.</summary>
public sealed record ActivityArea(double Latitude, double Longitude, double RadiusKm);

/// <summary>A directed route segment intersecting the search circle.</summary>
public sealed record OpportunitySegment(Guid DepartureStopId, string DepartureName, double DepartureLat, double DepartureLon,
    Guid ArrivalStopId, string ArrivalName, double ArrivalLat, double ArrivalLon, double DistanceKm);

/// <summary>A published, open itinerary with only the matching segments, in visit order.</summary>
public sealed record Opportunity(Guid Id, string Title, IReadOnlyList<OpportunitySegment> Segments);

/// <summary>An inbox entry about a matching itinerary opening or an editorial decision.</summary>
/// <param name="Id">The recipient's notification ID.</param>
/// <param name="ItineraryId">The related itinerary.</param>
/// <param name="ItineraryTitle">The itinerary's current display title.</param>
/// <param name="MatchingCaps">The distinct CAPs that matched at delivery. Decision notices have an empty list.</param>
/// <param name="CreatedAt">The delivery timestamp.</param>
/// <param name="Read">Whether the recipient has marked the message as read.</param>
/// <param name="Open">Whether the itinerary currently accepts proposals and has a segment.</param>
/// <param name="ProposalName">The experience name for a moderation notice.</param>
/// <param name="RejectionReason">The editor's rejection message, when applicable.</param>
/// <param name="ProposalId">The reviewed proposal's ID for opening its history.</param>
/// <param name="Outcome">The approval or rejection recorded at review time.</param>
/// <param name="DepartureName">The departure stop name of the reviewed segment.</param>
/// <param name="ArrivalName">The arrival stop name of the reviewed segment.</param>
/// <param name="MatchedArea">Whether the saved radius matched at delivery time.</param>
public sealed record ItineraryNotification(Guid Id, Guid ItineraryId, string ItineraryTitle,
    IReadOnlyList<string> MatchingCaps, DateTime CreatedAt, bool Read, bool Open,
    string? ProposalName, string? RejectionReason, Guid? ProposalId = null, string? Outcome = null,
    string? DepartureName = null, string? ArrivalName = null, bool MatchedArea = false);

/// <summary>The current activity area and inbox of one economic operator.</summary>
/// <param name="Caps">Active postal codes in five-digit form.</param>
/// <param name="Notifications">The operator's most recent messages first.</param>
/// <param name="NotificationsEnabled">The preference for future opportunity notices.</param>
/// <param name="Area">Optional search circle saved for future opening notices.</param>
public sealed record OperatorInbox(IReadOnlyList<string> Caps, IReadOnlyList<ItineraryNotification> Notifications,
    bool NotificationsEnabled, ActivityArea? Area = null);
