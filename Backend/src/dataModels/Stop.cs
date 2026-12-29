using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GYI.src.dataModels.interfaces;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>
/// A catalog stop with the coordinates and eligibility exposed to clients.
/// </summary>
public class Stop : IDataModel
{
    private decimal numericCap;
    private decimal price;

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
    public bool IsFree => Price == 0;

    /// <summary>Indicates whether the stop is currently open.</summary>
    /// <param name="currentTime">The current date and time.</param>
    /// <returns><see langword="true"/> if the stop is open; otherwise, <see langword="false"/>.</returns>
    public bool IsOpen(DateTime currentTime)
    {
        if (!WeekSchedule.TryGetValue(currentTime.DayOfWeek, out var hours)) return false;
        var time = TimeOnly.FromDateTime(currentTime);
        return hours.Open <= time && time <= hours.Close;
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
        set => price = value < 0 ? 0 : decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// A null schedule opens every day. In an explicit schedule, missing days are closed.
    /// </summary>
    [AllowNull]
    public Dictionary<DayOfWeek, TimeLapse> WeekSchedule
    {
        get;
        set => field = value is null ? GenerateDefaultSchedule() : NormalizeSchedule(value);
    } = GenerateDefaultSchedule();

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

    private static Dictionary<DayOfWeek, TimeLapse> GenerateDefaultSchedule() =>
        Enum.GetValues<DayOfWeek>().ToDictionary(day => day, _ => new TimeLapse(TimeOnly.MinValue, TimeOnly.MaxValue));

    private static Dictionary<DayOfWeek, TimeLapse> NormalizeSchedule(Dictionary<DayOfWeek, TimeLapse> schedule)
    {
        var normalized = new Dictionary<DayOfWeek, TimeLapse>(schedule.Count);
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            if (schedule.TryGetValue(day, out var hours) && hours is not null)
                normalized[day] = hours.Normalize();
        }
        return normalized;
    }

    /// <summary>One opening interval with minute precision and inclusive endpoints.</summary>
    public class TimeLapse(TimeOnly openingTime, TimeOnly closingTime)
    {
        // JSON binds the Open and Close properties through their minute-normalizing setters.
        [JsonConstructor]
        public TimeLapse() : this(default, default) { }

        private static TimeOnly ToMinute(TimeOnly time) => new(time.Hour, time.Minute);

        public TimeOnly Open
        {
            get;
            set => field = ToMinute(value);
        } = ToMinute(openingTime);

        public TimeOnly Close
        {
            get;
            set => field = ToMinute(value);
        } = ToMinute(closingTime);

        // Equal endpoints denote one hour. Reversed inputs describe a same-day interval.
        internal TimeLapse Normalize()
        {
            if (Open > Close) return new(Close, Open);
            if (Open == Close) Close = Close.AddHours(1);
            return this;
        }
    }
}
