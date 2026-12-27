using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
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
        DayOfWeek dayOfWeekToCheck = currentTime.DayOfWeek;

        if (!WeekSchedule.TryGetValue(dayOfWeekToCheck, out var detectedOpeningTime))
        {
            return false;
        }

        TimeOnly timeToCheck = TimeOnly.FromDateTime(currentTime);

        return detectedOpeningTime.Open <= timeToCheck && timeToCheck <= detectedOpeningTime.Close;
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
    /// The stop's weekly opening and closing times.
    /// If the class instance is initialized having this parameter provided as 'null', 
    ///     then a default populated Dictionary<> is constructed through a private static method.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public Dictionary<DayOfWeek, TimeLapse> WeekSchedule
    {
        get;
        set
        {
            if (value is null)
            {
                field = GenerateDefaultSchedule();  // opened 24/7 if no schedule is provided
                return;
            }

            var normalizedSchedule = new Dictionary<DayOfWeek, TimeLapse>(value.Count);
            foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
            {
                TimeLapse? timeLapse = value.TryGetValue(day, out var dayTimes) 
                                                            ? dayTimes : null;

                // If the day is not present in the provided schedule, it is considered closed for that day.    
                if (timeLapse is null)
                {
                    continue;  // Skip this day, leaving it closed in the normalized schedule.
                }

                if (timeLapse.Open.Equals(timeLapse.Close))  // when they are equal, the stop is considered open for one hour
                {
                    timeLapse.PostponeClosingTime(1, 0);
                    normalizedSchedule[day] = timeLapse;
                }
                else  // assuring that the opening time is less than or equal to the closing time
                {
                    normalizedSchedule[day] = timeLapse.Open > timeLapse.Close
                        ? new TimeLapse(timeLapse.Close, timeLapse.Open)
                        : timeLapse;
                }
            }
            field = normalizedSchedule;
        }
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


    // Private methods


    /// <summary>Generates a default schedule with all days open 24 hours.</summary>
    private static Dictionary<DayOfWeek, TimeLapse> GenerateDefaultSchedule()
    {
        var defaultSchedule = new Dictionary<DayOfWeek, TimeLapse>(7);
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            defaultSchedule[day] = new TimeLapse(TimeOnly.MinValue, TimeOnly.MaxValue);
        }

        return defaultSchedule;
    }


    // nestled private class


    public class TimeLapse(TimeOnly openingTime, TimeOnly closingTime)
    {
        // JSON binds the Open and Close properties through their minute-normalizing setters.
        [JsonConstructor]
        public TimeLapse() : this(default, default) { }

        private TimeOnly open = new(openingTime.Hour, openingTime.Minute);
        private TimeOnly close = new(closingTime.Hour, closingTime.Minute);

        public TimeOnly Open
        {
            get => open;
            set
            {
                open = new TimeOnly(value.Hour, value.Minute);
            }
        }

        public TimeOnly Close
        {
            get => close;
            set
            {
                close = new TimeOnly(value.Hour, value.Minute);
            }
        }

        internal void PostponeClosingTime(int hours, int minutes)
        {
            if (hours > 0)
            {
                this.close = this.close.AddHours(hours);
            }
            if (minutes > 0)
            {
                this.close = this.close.AddMinutes(minutes);
            }
        }
    }
}
