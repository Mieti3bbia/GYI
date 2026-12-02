using GYI.src.dataModels;
using ItineraryEntity = FYI.DataModels.Entities.Itinerary;
using GYI.src.enumerations;
using StopEntity = FYI.DataModels.Entities.Stop;

namespace GYI.src.factories;

/// <summary>
/// Builds and restores domain itinerary and stop models from persistence entities.
/// </summary>
public sealed class ItineraryFactory
{
    /// <summary>
    /// Creates a new pending, non-customizable itinerary owned by the given editor.
    /// </summary>
    /// <param name="editorId">The identifier of the editor who owns the itinerary.</param>
    /// <param name="title">The itinerary title.</param>
    /// <param name="theme">The itinerary theme.</param>
    /// <param name="description">The itinerary description.</param>
    /// <param name="geographicArea">The geographic area the itinerary covers.</param>
    /// <param name="stops">The itinerary's stops in visit order.</param>
    /// <returns>The new itinerary with a generated identifier.</returns>
    public Itinerary CreateNewItinerary(
        Guid editorId, string title, string theme, string description, string geographicArea, IReadOnlyList<Stop> stops)
    {
        return new Itinerary(new ItineraryEntity
        {
            Id = Guid.NewGuid(),
            Title = title,
            Theme = theme,
            Description = description,
            GeographicArea = geographicArea,
            Status = ItineraryStatus.Pending,
            IsCustomizable = false,
            CreatedBy = editorId
        }, stops);
    }

    /// <summary>
    /// Rebuilds an itinerary and its stops from stored rows.
    /// </summary>
    internal Itinerary RestoreItinerary(ItineraryEntity metadata, IEnumerable<StopEntity> stops) =>
        new(metadata, stops.Select(CreateNewStop));

    /// <summary>
    /// Wraps a stored stop row in its domain model.
    /// </summary>
    /// <param name="data">The stored stop row.</param>
    /// <returns>The client-facing stop.</returns>
    public Stop CreateNewStop(StopEntity data) => new(data);
}
