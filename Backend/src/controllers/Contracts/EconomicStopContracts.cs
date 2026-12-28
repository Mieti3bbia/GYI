using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using GYI.src.dataModels;

namespace FYI.Controllers;

/// <summary>Omission preserves an existing term. An explicit null removes it, while zero means until the start.</summary>
public record CancellationDeadlineInput
{
    [JsonNumberHandling(JsonNumberHandling.Strict)]
    public int? CancellationDeadlineHours
    {
        get;
        init
        {
            field = value;
            DeadlineSpecified = true;
        }
    }

    internal bool DeadlineSpecified { get; private init; }
}

/// <summary>The HTTP payload for proposing or revising an experience on an itinerary segment.</summary>
/// <param name="ItineraryId">The target itinerary.</param>
/// <param name="DepartureStopId">The first fixed stop of the directed segment.</param>
/// <param name="ArrivalStopId">The next fixed stop in visit order.</param>
/// <param name="Name">The experience name.</param>
/// <param name="Description">The description the editor reviews and visitors can read.</param>
/// <param name="Latitude">The experience location's latitude.</param>
/// <param name="Longitude">The experience location's longitude.</param>
/// <param name="Price">Amount in euros per person. Only an explicitly free experience may omit it.</param>
/// <param name="Revision">The version read by the operator, required when editing an existing proposal.</param>
/// <param name="Availability">Weekly ranges, or null when unspecified; an empty array means closed all week.</param>
/// <param name="DurationMinutes">The optional positive duration in minutes.</param>
public sealed record ProposeEconomicStop(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId,
    string? Name, string? Description, decimal? Latitude, decimal? Longitude, decimal? Price,
    [Range(1, int.MaxValue)] int? Revision = null,
    EconomicStopTimeRange?[]? Availability = null, int? DurationMinutes = null) : CancellationDeadlineInput
{
    /// <summary>Free or Paid. Only omission enables the price-only contract used by earlier clients.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PricingType
    {
        get;
        // A supplied JSON null is invalid, just like an empty label. An absent property stays null.
        init => field = value?.Trim() ?? string.Empty;
    }
}

/// <summary>The editorial decision on a specific economic stop revision.</summary>
/// <param name="Approve">True for approval and false for rejection.</param>
/// <param name="Reason">The required operator-facing message for a rejection.</param>
/// <param name="Revision">The version being reviewed. Omission selects version one.</param>
public sealed record ReviewEconomicStop([Required] bool? Approve, string? Reason,
    [Range(1, int.MaxValue)] int? Revision = null);

/// <summary>The operator's delivery preference for opportunity notifications.</summary>
/// <param name="NotificationsEnabled">Whether future matching itinerary openings generate a notice.</param>
public sealed record NotificationSettingsInput([Required] bool? NotificationsEnabled);

/// <summary>Required coordinates and a positive, finite radius for searches and notifications.</summary>
public sealed record ActivityAreaInput(
    [Required, Range(-90d, 90d)] double? Latitude,
    [Required, Range(-180d, 180d)] double? Longitude,
    [Required, Range(0d, double.MaxValue, MinimumIsExclusive = true)] double? RadiusKm)
{
    /// <summary>Called after MVC has checked all three required numbers and their ranges.</summary>
    public ActivityArea ToArea() => new(Latitude!.Value, Longitude!.Value, RadiusKm!.Value);
}
