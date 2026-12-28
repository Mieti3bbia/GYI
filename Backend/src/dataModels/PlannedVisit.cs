using System.Text.Json.Serialization;

namespace GYI.src.dataModels;

/// <summary>A transient result for one selected experience, including those covered by a package.</summary>
public sealed record PlannedVisit(Guid ExperienceId, DateTimeOffset? PlannedAt,
    DateTimeOffset? CancellationExpiry, string? CancellationStatus)
{
    public const string Possible = "Cancellation still possible";
    public const string Expired = "Cancellation deadline expired";

    // US11 permits up to Int32.MaxValue hours. Unix milliseconds also cover dates before year 1.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? CancellationExpiryUnixMilliseconds { get; init; }

    /// <summary>Weekly slots use Italian wall time. A visit can start at opening but not at closing.</summary>
    public static bool IsAvailable(EconomicStopVariant experience, DateTimeOffset start) =>
        experience.Availability is null ||
        EconomicStopTimeRange.AllowsStart(experience.Availability, VisitTime.AtVenue(start));

    /// <summary>Subtract elapsed hours in UTC, including on days with a clock change.</summary>
    public static PlannedVisit Calculate(EconomicStopVariant experience, DateTimeOffset? start, DateTimeOffset now)
    {
        if (start is not { } instant)
            return new(experience.Id, null, null, experience.CancellationDeadlineHours is null ? Possible : null);

        var local = VisitTime.AtVenue(instant);
        if (experience.CancellationDeadlineHours is not int hours)
            return new(experience.Id, local, null, Possible);

        if (hours > instant.UtcTicks / TimeSpan.TicksPerHour)
            return new(experience.Id, local, null, Expired)
            {
                CancellationExpiryUnixMilliseconds = instant.ToUnixTimeMilliseconds() -
                    (long)hours * TimeSpan.MillisecondsPerHour
            };

        var expiry = instant.ToUniversalTime().AddHours(-hours);
        return new(experience.Id, local, VisitTime.AtVenue(expiry), now <= expiry ? Possible : Expired);
    }
}
