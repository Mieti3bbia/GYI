using System.Globalization;

namespace GYI.src.dataModels;

/// <summary>Operator slots and visitor inputs use the venue's clock, regardless of the API host.</summary>
internal static class VisitTime
{
    private static readonly TimeZoneInfo Venue = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
    private static readonly string[] LocalFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"];
    private static readonly string[] InstantFormats = LocalFormats
        .SelectMany(format => new[] { format + "zzz", format + "'Z'" }).ToArray();

    internal static DateTimeOffset AtVenue(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Venue);

    internal static bool TryParse(string value, out DateTimeOffset instant)
    {
        if (!DateTime.TryParseExact(value, LocalFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var local))
            return DateTimeOffset.TryParseExact(value, InstantFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out instant);

        // A datetime-local field can contain a wall time skipped by the spring clock change.
        if (Venue.IsInvalidTime(local))
        {
            instant = default;
            return false;
        }
        instant = TimeZoneInfo.ConvertTimeToUtc(local, Venue);
        return true;
    }
}
