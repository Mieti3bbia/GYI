using System.Text.Json.Nodes;
using GYI.src.dataModels.interfaces;
using System.Globalization;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>
/// A catalog stop with the coordinates and eligibility exposed to clients.
/// </summary>
public class Stop : IDataModel
{
    private decimal numericCap;
    private decimal price;

    private Dictionary<DayOfWeek, (TimeOnly Open, TimeOnly Close)> weekSchedule = GenerateDefaultSchedule();

    internal decimal NumericCap { init => numericCap = value; }

    /// <summary>The stop's unique identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The stop's name.</summary>
    public required string Name { get; set; }

    /// <summary>The stop's description.</summary>
    public required string Description { get; set; }

    /// <summary>The stop's latitude.</summary>
    public required decimal Latitude { get; set; }

    /// <summary>The stop's longitude.</summary>
    public required decimal Longitude { get; set; }

    /// <summary>Whether the stop is fixed.</summary>
    public bool IsFixed { get; set; }

    /// <summary>Whether the stop is free.</summary>
    public bool IsFree => Price >= 0;

    /// <summary>Indicates whether the stop is currently open.</summary>
    /// <param name="currentTime">The current date and time.</param>
    /// <returns><see langword="true"/> if the stop is open; otherwise, <see langword="false"/>.</returns>
    public bool IsOpen(DateTime currentTime)
    {
        var dayOfWeek = currentTime.DayOfWeek;
        if (!WeekSchedule.TryGetValue(dayOfWeek, out var times))
        {
            return false;
        }

        var currentTimeOnly = TimeOnly.FromDateTime(currentTime);
        return times.Open <= currentTimeOnly && currentTimeOnly <= times.Close;
    }

    /// <summary>The stop's publication status.</summary>
    public required string Status { get; set; }

    /// <summary>The stop's postal code as five digits, or <see langword="null"/> when it is not a valid CAP.</summary>
    public string? Cap
    {
        get => numericCap is > 0 and <= 99999 && decimal.Truncate(numericCap) == numericCap
            ? numericCap.ToString("00000", CultureInfo.InvariantCulture)
            : null;
        set => numericCap = decimal.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var cap)
            ? cap
            : 0;
    }

    /// <summary>The stop's price.</summary>
    public required decimal Price
    {
        get => price;
        set => price = value < 0 ? 0 : value;
    }

    /// <summary>The stop's weekly opening and closing times.</summary>
    public Dictionary<DayOfWeek, (TimeOnly Open, TimeOnly Close)> WeekSchedule
    {
        get => weekSchedule;
        set
        {
            if (value is null)
            {
                weekSchedule = GenerateDefaultSchedule();
                return;
            }

            var normalizedSchedule = new Dictionary<DayOfWeek, (TimeOnly Open, TimeOnly Close)>(value.Count);
            foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
            {
                (TimeOnly Open, TimeOnly Close) times = value.TryGetValue(day, out var dayTimes) 
                                                            ? dayTimes : (TimeOnly.MinValue, TimeOnly.MaxValue);
                if (times.Open == times.Close)
                {
                    normalizedSchedule[day] = (TimeOnly.MinValue, TimeOnly.MaxValue);
                }
                else
                {
                    normalizedSchedule[day] = times.Open > times.Close
                        ? (times.Close, times.Open)
                        : times;
                }
            }
            weekSchedule = normalizedSchedule;
        }
    }

    /// <summary>The stop's municipality, or <see langword="null"/> when unknown.</summary>
    public string? Municipality { get; set; }

    /// <summary>The stop's province, or <see langword="null"/> when unknown.</summary>
    public string? Province { get; set; }

    /// <summary>The stop's source URL, or <see langword="null"/> for manually entered stops.</summary>
    public string? SourceUrl { get; set; }

    /// <summary>Optional cover image supplied by the editor.</summary>
    public string? CoverImageUrl { get; set; }

    /// <summary>The identifier of the user who proposed the stop, or <see langword="null"/> when unset.</summary>
    public Guid? ProposedBy { get; set; }

    /// <summary>When the stop was created, or <see langword="null"/> when unset.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>When the stop was last updated, or <see langword="null"/> when unset.</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>The identifier of the user who approved the stop, or <see langword="null"/> when unset.</summary>
    public Guid? ApprovedBy { get; set; }

    /// <summary>When the stop was approved, or <see langword="null"/> when unset.</summary>
    public DateTime? ApprovedAt { get; set; }

    /// <summary>Whether the stop is a valid fixed stop that an editor can add to an itinerary.</summary>
    public bool CanAddToItinerary =>
        IsFixed && Status == nameof(PublicationStatusEnum.Accepted)
        && Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180
        && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Description);

    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);


    // Private methods


    /// <summary>Generates a default schedule with all days open 24 hours.</summary>
    private static Dictionary<DayOfWeek, (TimeOnly Open, TimeOnly Close)> GenerateDefaultSchedule()
    {
        var defaultSchedule = new Dictionary<DayOfWeek, (TimeOnly Open, TimeOnly Close)>(7);
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            defaultSchedule[day] = (TimeOnly.MinValue, TimeOnly.MaxValue);
        }

        return defaultSchedule;
    }
}
