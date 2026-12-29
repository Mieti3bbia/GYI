using System.Text.Json.Serialization;
using GYI.src.enumerations;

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
/// <param name="PricingType">The validated tariff for the experience.</param>
/// <param name="Availability">Weekly ranges, or null when unspecified; an empty array means closed all week.</param>
/// <param name="DurationMinutes">The optional positive duration in minutes.</param>
/// <param name="CancellationDeadlineHours">Hours before the start, or null for unrestricted cancellation.</param>
public sealed record EconomicStopInput(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId,
    string Name, string Description, decimal Latitude, decimal Longitude, decimal Price, PricingType PricingType,
    EconomicStopTimeRange[]? Availability = null, int? DurationMinutes = null, int? CancellationDeadlineHours = null)
{
    // Omission means keep the saved deadline. Only an explicit null clears it.
    internal bool ClearCancellationDeadline { get; init; }

    internal EconomicStopInput ForRevisionOf(EconomicStopVariant current) =>
        CancellationDeadlineHours is null && !ClearCancellationDeadline
            ? this with { CancellationDeadlineHours = current.CancellationDeadlineHours }
            : this;

    /// <summary>Compare the fields subject to editorial review. A deadline is independent of that decision.</summary>
    internal bool MatchesReviewedContent(EconomicStopVariant current) =>
        DepartureStopId == current.DepartureStopId && ArrivalStopId == current.ArrivalStopId &&
        Name == current.Name && Description == current.Description &&
        Latitude == current.Latitude && Longitude == current.Longitude &&
        Price == current.Price && PricingType == current.PricingType &&
        DurationMinutes == current.DurationMinutes && MatchesAvailability(current.Availability);

    // Unspecified availability and an explicitly closed week have different meanings.
    private bool MatchesAvailability(EconomicStopTimeRange[]? current) =>
        Availability is null ? current is null : current is not null && Availability.SequenceEqual(current);
}

/// <summary>Experience details shared between proposal views and the public optional route choices.</summary>
/// <param name="Id">The proposal ID identifying the experience.</param>
/// <param name="DepartureStopId">The segment's departure stop ID.</param>
/// <param name="ArrivalStopId">The segment's arrival stop ID.</param>
/// <param name="Name">The experience name.</param>
/// <param name="Description">The description shown to the visitor after approval.</param>
/// <param name="Latitude">The map latitude.</param>
/// <param name="Longitude">The map longitude.</param>
/// <param name="Price">The price per person in euros. Zero represents a free experience.</param>
/// <param name="PricingType">The tariff stored for this version of the experience.</param>
/// <param name="Availability">Weekly ranges, or null when unspecified; an empty array means closed all week.</param>
/// <param name="DurationMinutes">The optional positive duration in minutes.</param>
/// <param name="CancellationDeadlineHours">Hours before the start, or null for unrestricted cancellation.</param>
public sealed record EconomicStopVariant(Guid Id, Guid DepartureStopId, Guid ArrivalStopId,
    string Name, string Description, decimal Latitude, decimal Longitude, decimal Price, PricingType PricingType,
    EconomicStopTimeRange[]? Availability = null, int? DurationMinutes = null, int? CancellationDeadlineHours = null)
{
    /// <summary>Live average rounded to one decimal place, or null when no score is available.</summary>
    public decimal? AverageScore { get; init; }
    /// <summary>Includes scores whose comments were hidden or omitted.</summary>
    public int RatingCount { get; init; }
    /// <summary>One-based rank within a segment, or null when the editor has not enabled ranking.</summary>
    public int? Position { get; init; }
}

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
/// <param name="CopiedFromId">The original proposal ID for a copy, retained if the original is deleted.</param>
/// <param name="CopiedAt">The creation time of a copy.</param>
public sealed record EconomicStopProposal(EconomicStopVariant Stop, Guid ItineraryId, string ItineraryTitle,
    string DepartureName, string ArrivalName, string Status, string OperatorName, string? RejectionReason,
    int Revision, DateTime UpdatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ResubmittedFromId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CopiedFromId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? CopiedAt = null);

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
