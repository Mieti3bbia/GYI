using System.Text.Json.Nodes;
using GYI.src.dataModels.interfaces;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>
/// A read-only view of an itinerary exposed to clients, including its stops in visit order.
/// </summary>
public sealed class Itinerary : IDataModel
{
    internal Itinerary(GYI.DataModels.Entities.Itinerary metadata, IEnumerable<Stop> stops)
    {
        Metadata = metadata;
        Stops = Array.AsReadOnly(stops.ToArray());
    }

    internal GYI.DataModels.Entities.Itinerary Metadata { get; }

    /// <summary>The itinerary's unique identifier.</summary>
    public Guid Id => Metadata.Id;

    /// <summary>The itinerary's title.</summary>
    public string Title => Metadata.Title;

    /// <summary>The itinerary's theme, or <see langword="null"/> when unset.</summary>
    public string? Theme => Metadata.Theme;

    /// <summary>The itinerary's description.</summary>
    public string Description => Metadata.Description;

    /// <summary>The geographic area the itinerary covers, or <see langword="null"/> when unset.</summary>
    public string? GeographicArea => Metadata.GeographicArea;

    /// <summary>The itinerary's publication status.</summary>
    public ItineraryStatus Status => Metadata.Status;

    /// <summary>Whether the itinerary accepts stops that charge a fee.</summary>
    public bool AcceptsEconomicStops => Metadata.AcceptsEconomicStops;

    /// <summary>The average trip price in euro, or <see langword="null"/> when economic stops are not accepted.</summary>
    public decimal? AverageTripPrice => Metadata.AverageTripPrice;

    /// <summary>The itinerary's stops in visit order.</summary>
    public IReadOnlyList<Stop> Stops { get; }

    /// <summary>
    /// Returns the consecutive segments between the itinerary's stops.
    /// </summary>
    /// <returns>One segment per adjacent pair of stops, ordered by visit order.</returns>
    public IReadOnlyList<Segment> GetSegments() =>
        Stops.Zip(Stops.Skip(1), (departure, arrival) => (departure, arrival))
             .Select((pair, index) => new Segment(Id, pair.departure.Id, pair.arrival.Id, index + 1))
             .ToArray();

    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);
}

/// <summary>
/// An itinerary with route segments near an economic operator's location.
/// </summary>
public sealed record ItineraryOpportunity(
    Guid Id, string Title, IReadOnlyList<OpportunitySegment> Segments);

/// <summary>
/// A matching itinerary segment, with the names of its endpoint stops.
/// </summary>
public sealed record OpportunitySegment(
    int Order,
    string DepartureStopName,
    string? DepartureMunicipality,
    string ArrivalStopName,
    string? ArrivalMunicipality);
