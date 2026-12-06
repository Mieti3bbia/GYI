using Itinerary = GYI.src.dataModels.Itinerary;
using Stop = FYI.DataModels.Entities.Stop;
using GYI.src.enumerations;
using DraftChanges = GYI.src.dataModels.DraftChanges;
using DraftStopChange = GYI.src.dataModels.DraftStopChange;
using DraftStopDetails = GYI.src.dataModels.DraftStopDetails;
using ItineraryFields = GYI.src.dataModels.ItineraryFields;

namespace FYI.Managers.Database;

/// <summary>
/// Coordinates persistence calls for the application layer, delegating to an <see cref="IDBService"/>.
/// </summary>
public sealed class DBManager(IDBService service)
{
    /// <summary>
    /// Returns every catalog stop that is not owned by a draft itinerary.
    /// </summary>
    public Task<IReadOnlyList<Stop>> GetStopsAsync(CancellationToken ct) => service.GetStopsAsync(ct);

    /// <summary>
    /// Inserts a fixed catalog stop proposed by the given editor.
    /// </summary>
    /// <returns>The inserted stop, or <see langword="null"/> when a duplicate catalog stop exists.</returns>
    public Task<Stop?> CreateCatalogStopAsync(Guid editor, DraftStopDetails details, CancellationToken ct) =>
        service.CreateCatalogStopAsync(editor, details, ct);

    /// <summary>
    /// Returns fixed, accepted catalog stops, optionally restricted to a set of identifiers.
    /// </summary>
    public Task<IReadOnlyList<Stop>> GetFixedStopsAsync(Guid[]? ids, CancellationToken ct) =>
        service.GetFixedStopsAsync(ids, ct);

    /// <summary>
    /// Lists itineraries visible to an editor, or every confirmed itinerary when no editor is given.
    /// </summary>
    public Task<IReadOnlyList<(Guid Id, string Title, ItineraryStatus Status)>> GetItinerariesAsync(
        Guid? editor, CancellationToken ct) => service.GetItinerariesAsync(editor, ct);

    /// <summary>
    /// Loads one itinerary with its stops in visit order, when the given editor may see it.
    /// </summary>
    /// <returns>The stored itinerary, or <see langword="null"/> when it is missing or not visible.</returns>
    public Task<StoredItinerary?> RetrieveItineraryAsync(Guid? editor, Guid id, CancellationToken ct) =>
        service.GetItineraryAsync(editor, id, ct);

    /// <summary>
    /// Deletes an itinerary owned by the editor and its private stops.
    /// </summary>
    public Task<ItineraryWriteResult> DeleteItineraryAsync(Guid editor, Guid id, CancellationToken ct) =>
        service.DeleteItineraryAsync(editor, id, ct);

    /// <summary>
    /// Publishes a pending itinerary owned by the editor.
    /// </summary>
    public Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid editor, Guid id, CancellationToken ct) =>
        service.ConfirmItineraryAsync(editor, id, ct);

    /// <summary>
    /// Records whether a confirmed itinerary accepts economic stops.
    /// </summary>
    /// <returns><see langword="true"/> when the itinerary was updated; otherwise <see langword="false"/>.</returns>
    public Task<bool> UpdateParticipationAsync(Guid editor, Guid id, bool accepts, CancellationToken ct) =>
        service.UpdateParticipationAsync(editor, id, accepts, ct);

    /// <summary>
    /// Inserts a new draft itinerary and its stop links in a single transaction.
    /// </summary>
    public Task<ItineraryWriteResult> SaveItineraryAsync(Itinerary itinerary, DraftStopChange[] stops, CancellationToken ct) =>
        service.SaveItineraryAsync(itinerary.Metadata, stops, ct);

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the editor.
    /// </summary>
    public Task<ItineraryWriteResult> UpdateItineraryStopsAsync(
        Guid editor, Guid id, Guid[] stopIds, CancellationToken ct) =>
        service.UpdateItineraryStopsAsync(editor, id, stopIds, ct);

    /// <summary>
    /// Updates the details and stop selection of a draft itinerary owned by the editor.
    /// </summary>
    public Task<ItineraryWriteResult> UpdateItineraryAsync(
        Guid editor, Guid id, DraftChanges changes, CancellationToken ct) =>
        service.UpdateItineraryAsync(editor, id, changes, ct);

    /// <summary>
    /// Applies a route revision to a published itinerary and returns it to draft.
    /// </summary>
    public Task<ItineraryWriteResult> ProposeRevisionAsync(Guid editor, Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct) =>
        service.ProposeRevisionAsync(editor, id, stops, fields, acceptsEconomicStops, ct);
}
