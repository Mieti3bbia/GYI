namespace GYI.src.dataModels;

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
/// <param name="PackageId">The stable package ID for a decision on a modification.</param>
/// <param name="PackageRevision">The specific submission reviewed by the editor.</param>
public sealed record ItineraryNotification(Guid Id, Guid ItineraryId, string ItineraryTitle,
    IReadOnlyList<string> MatchingCaps, DateTime CreatedAt, bool Read, bool Open,
    string? ProposalName, string? RejectionReason, Guid? ProposalId = null, string? Outcome = null,
    string? DepartureName = null, string? ArrivalName = null, bool MatchedArea = false,
    Guid? PackageId = null, int? PackageRevision = null);

/// <summary>The current activity area and inbox of one economic operator.</summary>
/// <param name="Caps">Active postal codes in five-digit form.</param>
/// <param name="Notifications">The operator's most recent messages first.</param>
/// <param name="NotificationsEnabled">The preference for future opportunity notices.</param>
/// <param name="Area">Optional search circle saved for future opening notices.</param>
public sealed record OperatorInbox(IReadOnlyList<string> Caps, IReadOnlyList<ItineraryNotification> Notifications,
    bool NotificationsEnabled, ActivityArea? Area = null);
