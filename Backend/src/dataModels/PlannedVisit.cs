using System.Globalization;
using System.Text.Json.Serialization;

namespace GYI.src.dataModels;

/// <summary>A transient result for one selected experience, including those covered by a package.</summary>
public sealed record PlannedVisit(Guid ExperienceId, DateTimeOffset? PlannedAt,
    DateTimeOffset? CancellationExpiry, string? CancellationStatus)
{
    public const string Possible = "Cancellation still possible";
    public const string Expired = "Cancellation deadline expired";
    internal static readonly TimeZoneInfo VenueZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    // US11 permits up to Int32.MaxValue hours. Unix milliseconds also cover dates before year 1.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? CancellationExpiryUnixMilliseconds { get; init; }

    /// <summary>Weekly slots use Italian wall time. A visit can start at opening but not at closing.</summary>
    public static bool IsAvailable(EconomicStopVariant experience, DateTimeOffset start)
    {
        if (experience.Availability is null) return true;
        var local = TimeZoneInfo.ConvertTime(start, VenueZone);
        var day = local.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)local.DayOfWeek;
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return experience.Availability.Any(slot => slot.Day == day &&
            string.CompareOrdinal(slot.Start, time) <= 0 && string.CompareOrdinal(time, slot.End) < 0);
    }

    /// <summary>Subtract elapsed hours in UTC, including on days with a clock change.</summary>
    public static PlannedVisit Calculate(EconomicStopVariant experience, DateTimeOffset? start, DateTimeOffset now)
    {
        var local = start is { } date ? TimeZoneInfo.ConvertTime(date, VenueZone) : (DateTimeOffset?)null;
        if (experience.CancellationDeadlineHours is not int hours)
            return new(experience.Id, local, null, Possible);
        if (start is null) return new(experience.Id, null, null, null);

        if (hours > start.Value.UtcTicks / TimeSpan.TicksPerHour)
            return new(experience.Id, local, null, Expired)
            {
                CancellationExpiryUnixMilliseconds = start.Value.ToUnixTimeMilliseconds() -
                    (long)hours * TimeSpan.MillisecondsPerHour
            };
        var expiry = start.Value.ToUniversalTime().AddHours(-hours);
        return new(experience.Id, local, TimeZoneInfo.ConvertTime(expiry, VenueZone),
            now <= expiry ? Possible : Expired);
    }
}
