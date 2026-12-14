using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GYI.src.dataModels.interfaces;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>Catalog entry with a short preview, independent of the full route and stops.</summary>
public sealed record ItineraryListing(Guid Id, string Title, ItineraryStatus Status, ItineraryTheme? Theme, string Description);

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

    /// <summary>
    /// Returns the consecutive segments between the itinerary's stops.
    /// </summary>
    /// <returns>One segment per adjacent pair of stops, ordered by visit order.</returns>
    public IReadOnlyList<Segment> GetSegments() =>
        Stops.Zip(Stops.Skip(1))
             .Select((pair, index) => new Segment(Id, pair.First.Id, pair.Second.Id, index + 1))
             .ToArray();

    /// <summary>
    /// Adds a stop to the orderedStopsList of this itinerary at the specified index.
    ///     The index is 0-based, and if it is negative, the stop will be added at the end of the list.
    ///     When inserting a stop at a specific index, the item previously at that index will become the next item of the inserted stop, 
    ///         so to insert a stop as the last item, the index must exceed the last index of the list by one or be negative (or not provided).
    /// The method ensures that the same stop is not added in two consecutive positions, which would be an invalid itinerary.
    /// </summary>
    /// <returns>The operation outcome.</returns>
    public bool AddFacultativeStop(Stop stop, int index = -1)
    {
        if (!AcceptsEconomicStops || stop.IsFixed)
        {
            return false;
        }

        if(index < 0 || index > Stops.Count-1)
        {
            index = Stops.Count; // To insert item as last the index must exceed the last index
        }
        bool hasNext = index < Stops.Count - 1; // check to avoid out of bound exception

        // Ensuring to not have the same stop in two consecutive positions, which would be an invalid itinerary.
        if(Stops[index-1].Equals(stop) || // check the previous element
            hasNext && Stops[index].Equals(stop)) // check the next element (if there is one)
        {
            return false; // insertion refused
        }

        Stops.Insert(index, stop);
        return Stops[index].Equals(stop);
    }

    /// <summary>Returns accepted stops in visit order.</summary>
    public List<Stop> GetApprovedStops() =>
        Stops.Where(stop => stop.Status == nameof(PublicationStatusEnum.Accepted)).ToList();

    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);
}
