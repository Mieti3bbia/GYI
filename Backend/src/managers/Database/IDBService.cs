using FYI.DataModels.Entities;

using GYI.src.enumerations;
using DraftChanges = GYI.src.dataModels.DraftChanges;
using DraftStopChange = GYI.src.dataModels.DraftStopChange;
using DraftStopDetails = GYI.src.dataModels.DraftStopDetails;
using ItineraryFields = GYI.src.dataModels.ItineraryFields;

namespace FYI.Managers.Database;

/// <summary>
/// Defines the persistence operations the application performs against the <c>fyi</c> schema.
/// </summary>
/// <remarks>
/// Implementations exchange entity POCOs; they do not map domain types. Editor-scoped operations
/// accept the acting editor's identifier and only read or write rows that editor owns.
/// </remarks>
public interface IDBService
{
    /// <summary>
    /// Returns every catalog stop that is not owned by a draft itinerary, ordered by province,
    /// municipality, name, and identifier.
    /// </summary>
    Task<IReadOnlyList<Stop>> GetStopsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Inserts a fixed catalog stop proposed by an editor.
    /// </summary>
    /// <returns>The inserted stop, or <see langword="null"/> when a catalog stop with the same name,
    /// coordinates, or source URL already exists.</returns>
    Task<Stop?> CreateCatalogStopAsync(Guid editor, DraftStopDetails details, CancellationToken cancellationToken);

    /// <summary>
    /// Returns fixed, accepted catalog stops that have valid coordinates and text.
    /// </summary>
    /// <param name="ids">Stop identifiers to restrict the result to, or <see langword="null"/> for all fixed stops.</param>
    Task<IReadOnlyList<Stop>> GetFixedStopsAsync(Guid[]? ids, CancellationToken cancellationToken);

    /// <summary>
    /// Lists itineraries visible to an editor, or every confirmed itinerary when no editor is given.
    /// </summary>
    /// <param name="editor">The acting editor, or <see langword="null"/> to return only confirmed itineraries.</param>
    Task<IReadOnlyList<(Guid Id, string Title, ItineraryStatus Status)>> GetItinerariesAsync(
        Guid? editor, CancellationToken cancellationToken);

    /// <summary>
    /// Loads one itinerary with its stops in visit order, when the given editor may see it.
    /// </summary>
    /// <returns>The itinerary and its stops, or <see langword="null"/> when it is missing or not visible to the editor.</returns>
    Task<StoredItinerary?> GetItineraryAsync(Guid? editor, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes an itinerary owned by the editor and its private stops, preserving catalog stops.
    /// </summary>
    Task<ItineraryWriteResult> DeleteItineraryAsync(Guid editor, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Publishes a pending itinerary owned by the editor.
    /// </summary>
    /// <returns><see cref="ItineraryWriteResult.Saved"/> on success; otherwise the reason the write failed.</returns>
    Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid editor, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Records whether a confirmed itinerary accepts economic stops.
    /// </summary>
    /// <returns><see langword="true"/> when the itinerary was updated; otherwise <see langword="false"/>.</returns>
    Task<bool> UpdateParticipationAsync(Guid editor, Guid id, bool accepts, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts a new draft itinerary and its stop links in a single transaction.
    /// </summary>
    Task<ItineraryWriteResult> SaveItineraryAsync(
        Itinerary itinerary, DraftStopChange[] stops, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the editor.
    /// </summary>
    Task<ItineraryWriteResult> UpdateItineraryStopsAsync(
        Guid editor, Guid id, Guid[] stopIds, CancellationToken cancellationToken);

    /// <summary>
    /// Updates the details and stop selection of a draft itinerary owned by the editor.
    /// </summary>
    Task<ItineraryWriteResult> UpdateItineraryAsync(
        Guid editor, Guid id, DraftChanges changes, CancellationToken cancellationToken);

    /// <summary>
    /// Updates a published itinerary and returns it to draft if its details or route change.
    /// </summary>
    Task<ItineraryWriteResult> ProposeRevisionAsync(Guid editor, Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken cancellationToken);
}

/// <summary>
/// An itinerary with its stops loaded in visit order.
/// </summary>
/// <param name="Metadata">The itinerary row.</param>
/// <param name="Stops">The itinerary's stops, ordered by the itinerary's stop links.</param>
public sealed record StoredItinerary(Itinerary Metadata, IReadOnlyList<Stop> Stops);

/// <summary>
/// The outcome of an itinerary write operation.
/// </summary>
public enum ItineraryWriteResult
{
    /// <summary>The write succeeded.</summary>
    Saved,

    /// <summary>Another itinerary already uses the requested title.</summary>
    TitleConflict,

    /// <summary>The itinerary does not exist or is not owned by the editor.</summary>
    NotFound,

    /// <summary>One or more selected fixed stops are no longer available.</summary>
    UnavailableStops,

    /// <summary>The selection contains duplicate stops.</summary>
    DuplicateStops,

    /// <summary>The itinerary lacks the required fields or minimum number of stops.</summary>
    IncompleteItinerary,

    /// <summary>The itinerary is no longer published.</summary>
    NotPublished,

    /// <summary>The proposal has no changes or attempts to edit the details of an existing stop.</summary>
    InvalidRevision,

    /// <summary>Other records still reference the itinerary or its private stops.</summary>
    HasDependencies
}
