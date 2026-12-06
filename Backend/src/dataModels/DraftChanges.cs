namespace GYI.src.dataModels;

/// <summary>
/// The editable fields of a draft itinerary.
/// </summary>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers.</param>
/// <param name="Stops">The stops that make up the itinerary, in visit order.</param>
/// <param name="AcceptsEconomicStops">The participation choice, or null to leave a draft's choice as it is.</param>
public sealed record DraftChanges(
    string Title, string Theme, string Description, string GeographicArea, DraftStopChange[] Stops,
    bool? AcceptsEconomicStops = null);

public sealed record ItineraryFields(string Title, string Theme, string Description, string GeographicArea);

/// <summary>
/// A single stop selection within a draft itinerary.
/// </summary>
/// <param name="StopId">The identifier of an existing catalog stop, or <see langword="null"/> when the stop is new.</param>
/// <param name="Details">The details of a new stop, or <see langword="null"/> when an existing stop is reused.</param>
public sealed record DraftStopChange(Guid? StopId, DraftStopDetails? Details);

/// <summary>
/// The fields captured for a stop created as part of a draft itinerary or the catalog.
/// </summary>
/// <param name="Name">The stop name.</param>
/// <param name="Description">The stop description.</param>
/// <param name="Latitude">The stop latitude.</param>
/// <param name="Longitude">The stop longitude.</param>
/// <param name="Cap">The postal code (CAP) as five digits.</param>
/// <param name="Price">The stop price.</param>
/// <param name="Municipality">The stop municipality.</param>
/// <param name="Province">The stop province.</param>
/// <param name="SourceUrl">An optional <c>http</c> or <c>https</c> source URL.</param>
public sealed record DraftStopDetails(
    string? Name, string? Description, decimal? Latitude, decimal? Longitude,
    string? Cap, decimal? Price, string? Municipality, string? Province, string? SourceUrl);
