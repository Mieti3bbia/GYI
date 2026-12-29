using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GYI.src.dataModels.interfaces;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>Catalog entry with a short preview, independent of the full route and stops.</summary>
public sealed record ItineraryListing(Guid Id, string Title, ItineraryStatus Status, ItineraryTheme? Theme, string Description);

/// <summary>One publication decision, shown only in the owning editor's history.</summary>
public sealed record PublicationDecision(ItineraryStatus PreviousStatus, ItineraryStatus Status,
    string EditorName, DateTime DecidedAt);

/// <summary>
/// An itinerary exposed to clients, including its stops in visit order.
/// </summary>
public class Itinerary : IDataModel
{
    /// <summary>The itinerary's unique identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The itinerary's title.</summary>
    public required string Title { get; set; }

    /// <summary>The itinerary's theme, or <see langword="null"/> when unset.</summary>
    public ItineraryTheme? Theme { get; set; }

    /// <summary>The itinerary's description.</summary>
    public required string Description { get; set; }

    /// <summary>The geographic area the itinerary covers, or <see langword="null"/> when unset.</summary>
    public string? GeographicArea { get; set; }

    /// <summary>The itinerary's publication status.</summary>
    public required ItineraryStatus Status { get; set; }

    /// <summary>Newest decision first. Only the editor detail contract exposes these records.</summary>
    [JsonIgnore]
    public List<PublicationDecision> PublicationHistory { get; } = [];

    /// <summary>Operator packages loaded in the same visibility scope as the itinerary.</summary>
    [JsonIgnore]
    public IReadOnlyList<ExperiencePackage> Packages { get; internal set; } = [];

    /// <summary>Whether economic operators can propose optional experiences.</summary>
    public bool AcceptsEconomicStops { get; set; }

    /// <summary>The customization flag stored with the itinerary.</summary>
    [JsonIgnore]
    public bool IsCustomizable { get; set; }

    /// <summary>The identifier of the user who created the itinerary, or <see langword="null"/> when unset.</summary>
    public Guid? CreatedBy { get; set; }

    /// <summary>The identifier of the user who last updated the itinerary, or <see langword="null"/> when unset.</summary>
    public Guid? UpdatedBy { get; set; }

    /// <summary>When the itinerary was created, or <see langword="null"/> when unset.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>When the itinerary was last updated, or <see langword="null"/> when unset.</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>The itinerary's stops in visit order.</summary>
    public List<Stop> Stops { get; set; } = [];

    /// <summary>Directed pairs with ranking enabled for this itinerary, independent of their position on the route.</summary>
    internal HashSet<(Guid Departure, Guid Arrival)> RankedSegments { get; } = [];

    /// <summary>
    /// Returns the consecutive segments between the itinerary's stops.
    /// </summary>
    /// <returns>One segment per adjacent pair of stops, ordered by visit order.</returns>
    public IReadOnlyList<Segment> GetSegments()
    {
        if (Stops.Count < 2) return [];

        var segments = new Segment[Stops.Count - 1];
        for (var index = 0; index < segments.Length; index++)
        {
            var departure = Stops[index].Id;
            var arrival = Stops[index + 1].Id;
            segments[index] = new Segment(Id, departure, arrival, index + 1)
            {
                RankingEnabled = RankedSegments.Contains((departure, arrival))
            };
        }
        return segments;
    }

    /// <summary>Inserts an optional stop without repeating it on either side of the insertion point.</summary>
    /// <param name="stop">The experience to add to the visitor's route.</param>
    /// <param name="index">Zero-based insertion position. Positions outside the list append the stop.</param>
    public bool AddFacultativeStop(Stop stop, int index = -1)
    {
        if (!AcceptsEconomicStops || stop.IsFixed) return false;

        if (index < 0 || index > Stops.Count) index = Stops.Count;
        // The item currently at index becomes the next stop, even at the last occupied position.
        if (index > 0 && Stops[index - 1].Equals(stop)) return false;
        if (index < Stops.Count && Stops[index].Equals(stop)) return false;

        Stops.Insert(index, stop);
        return true;
    }

    /// <summary>Returns accepted stops in visit order.</summary>
    public List<Stop> GetApprovedStops() =>
        Stops.Where(stop => stop.Status == nameof(PublicationStatusEnum.Accepted)).ToList();

    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);
}
