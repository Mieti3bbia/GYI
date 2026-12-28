using System.Globalization;

namespace GYI.src.dataModels;

/// <summary>A weekly slot, with Monday = 1 and Sunday = 7. Adjacent slots can share a boundary.</summary>
public sealed record EconomicStopTimeRange(int Day, string? Start, string? End)
{
    private const string Format = "HH:mm";

    internal bool IsValid() =>
        Day is >= 1 and <= 7 && TryRead(Start, out var start) && TryRead(End, out var end) && start < end;

    private static bool TryRead(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    // Validated HH:mm values have the same ordinal and chronological order.
    internal bool OverlapsNext(EconomicStopTimeRange next) =>
        Day == next.Day && string.CompareOrdinal(End, next.Start) > 0;

    internal static bool AllowsStart(IEnumerable<EconomicStopTimeRange> slots, DateTimeOffset local)
    {
        var day = local.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)local.DayOfWeek;
        var time = local.ToString(Format, CultureInfo.InvariantCulture);
        return slots.Any(slot => slot.Day == day &&
            string.CompareOrdinal(slot.Start, time) <= 0 && string.CompareOrdinal(time, slot.End) < 0);
    }
}
