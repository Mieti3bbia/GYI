using FYI.Managers.Database;
using GYI.src.dataModels;
using GYI.src.enumerations;
using GYI.src.factories;

namespace FYI.Application;

/// <summary>
/// Orchestrates itinerary and stop use cases, authorizing the acting editor and translating
/// persistence results into domain models.
/// </summary>
public sealed class Coordinator(SecurityManager security, ItineraryFactory factory, DBManager database)
{
    /// <summary>
    /// Creates a fixed catalog stop proposed by the acting editor.
    /// </summary>
    /// <returns>The new stop, or <see langword="null"/> when a catalog stop with the same name,
    /// coordinates, or source URL already exists.</returns>
    public async Task<Stop?> CreateCatalogStopAsync(DraftStopDetails details, CancellationToken ct)
    {
        var stop = await database.CreateCatalogStopAsync(security.AuthorizeEditor(), details, ct);
        return stop is null ? null : factory.CreateNewStop(stop);
    }

    /// <summary>
    /// Returns every catalog stop that is not owned by a draft itinerary.
    /// </summary>
    public async Task<IReadOnlyList<Stop>> GetStopsAsync(CancellationToken ct)
    {
        security.AuthorizeEditor();
        var stops = await database.GetStopsAsync(ct);
        return stops.Select(factory.CreateNewStop).ToArray();
    }

    /// <summary>
    /// Returns the fixed, accepted catalog stops that can be added to an itinerary.
    /// </summary>
    public async Task<IReadOnlyList<Stop>> GetFixedStopsAsync(CancellationToken ct)
    {
        security.AuthorizeEditor();
        var stops = await database.GetFixedStopsAsync(null, ct);
        return stops.Select(factory.CreateNewStop).ToArray();
    }

    /// <summary>
    /// Returns the acting editor's pending and confirmed itineraries.
    /// </summary>
    public Task<IReadOnlyList<(Guid Id, string Title, ItineraryStatus Status)>> GetItinerariesAsync(
        CancellationToken ct) => database.GetItinerariesAsync(security.AuthorizeEditor(), ct);

    /// <summary>
    /// Returns every confirmed itinerary for anonymous access.
    /// </summary>
    public Task<IReadOnlyList<(Guid Id, string Title, ItineraryStatus Status)>> GetPublicItinerariesAsync(
        CancellationToken ct) => database.GetItinerariesAsync(null, ct);

    /// <summary>
    /// Publishes a draft itinerary owned by the acting editor.
    /// </summary>
    public Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid id, CancellationToken ct) =>
        database.ConfirmItineraryAsync(security.AuthorizeEditor(), id, ct);

    /// <summary>
    /// Updates whether a confirmed itinerary accepts economic stops.
    /// </summary>
    /// <returns><see langword="true"/> when the itinerary was updated; otherwise <see langword="false"/>.</returns>
    public Task<bool> UpdateParticipationAsync(Guid id, bool accepts, CancellationToken ct) =>
        database.UpdateParticipationAsync(security.AuthorizeEditor(), id, accepts, ct);

    /// <summary>
    /// Loads an itinerary visible to the acting editor.
    /// </summary>
    /// <returns>The itinerary, or <see langword="null"/> when it is missing or not owned by the editor.</returns>
    public Task<Itinerary?> RetrieveItineraryAsync(Guid id, CancellationToken ct) =>
        RetrieveItineraryAsync(security.AuthorizeEditor(), id, ct);

    /// <summary>
    /// Deletes an itinerary owned by the acting editor.
    /// </summary>
    public Task<ItineraryWriteResult> DeleteItineraryAsync(Guid id, CancellationToken ct) =>
        database.DeleteItineraryAsync(security.AuthorizeEditor(), id, ct);

    /// <summary>
    /// Loads one confirmed itinerary for anonymous access.
    /// </summary>
    /// <returns>The itinerary, or <see langword="null"/> when it is missing or not confirmed.</returns>
    public Task<Itinerary?> RetrievePublicItineraryAsync(Guid id, CancellationToken ct) =>
        RetrieveItineraryAsync(null, id, ct);

    private async Task<Itinerary?> RetrieveItineraryAsync(Guid? editor, Guid id, CancellationToken ct)
    {
        var result = await database.RetrieveItineraryAsync(editor, id, ct);
        return result is null ? null : factory.RestoreItinerary(result.Metadata, result.Stops);
    }

    /// <summary>
    /// Creates a pending draft itinerary for the acting editor.
    /// </summary>
    /// <returns>The new itinerary, or <see langword="null"/> when the title is already in use.</returns>
    /// <exception cref="StopSelectionException">The selection contains duplicate or unavailable stops.</exception>
    public async Task<Itinerary?> CreateItineraryAsync(DraftChanges changes, CancellationToken ct)
    {
        var editor = security.AuthorizeEditor();
        ValidateDistinctStops(ExistingIds(changes.Stops));
        var itinerary = factory.CreateNewItinerary(editor, changes.Title, changes.Theme,
            changes.Description, changes.GeographicArea, []);
        itinerary.AcceptsEconomicStops = changes.AcceptsEconomicStops ?? false;
        var result = await database.SaveItineraryAsync(itinerary, changes.Stops, ct);
        EnsureValidSelection(result);
        return result == ItineraryWriteResult.Saved ? itinerary : null;
    }

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <returns><see langword="true"/> when the selection was updated; otherwise <see langword="false"/>.</returns>
    /// <exception cref="StopSelectionException">The selection contains duplicate or unavailable stops.</exception>
    public async Task<bool> UpdateItineraryStopsAsync(Guid id, Guid[] stopIds, CancellationToken ct)
    {
        var editor = security.AuthorizeEditor();
        ValidateDistinctStops(stopIds);
        var result = await database.UpdateItineraryStopsAsync(editor, id, stopIds, ct);
        EnsureValidSelection(result);
        return result == ItineraryWriteResult.Saved;
    }

    /// <summary>
    /// Updates the details and stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <exception cref="StopSelectionException">The selection contains duplicate or unavailable stops.</exception>
    public async Task<ItineraryWriteResult> UpdateItineraryAsync(Guid id, DraftChanges changes, CancellationToken ct)
    {
        var editor = security.AuthorizeEditor();
        ValidateDistinctStops(ExistingIds(changes.Stops));
        var result = await database.UpdateItineraryAsync(editor, id, changes, ct);
        EnsureValidSelection(result);
        return result;
    }

    /// <summary>
    /// Proposes a revision to a published route owned by the acting editor.
    /// </summary>
    public async Task<ItineraryWriteResult> ProposeRevisionAsync(Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct)
    {
        var editor = security.AuthorizeEditor();
        ValidateDistinctStops(ExistingIds(stops));
        var result = await database.ProposeRevisionAsync(editor, id, stops, fields, acceptsEconomicStops, ct);
        EnsureValidSelection(result);
        return result;
    }

    private static Guid[] ExistingIds(DraftStopChange[] stops) =>
        stops.Where(stop => stop.StopId.HasValue).Select(stop => stop.StopId!.Value).ToArray();

    private static void ValidateDistinctStops(Guid[] ids)
    {
        if (ids.Distinct().Count() != ids.Length)
        {
            throw new StopSelectionException("Scegli tappe fisse distinte.");
        }
    }

    private static void EnsureValidSelection(ItineraryWriteResult result)
    {
        if (result == ItineraryWriteResult.UnavailableStops)
        {
            throw new StopSelectionException("Una o più tappe fisse non sono disponibili.");
        }
        if (result == ItineraryWriteResult.DuplicateStops)
        {
            throw new StopSelectionException("Scegli tappe fisse distinte.");
        }
        if (result == ItineraryWriteResult.IncompleteItinerary)
        {
            throw new StopSelectionException("Aggiungi almeno due tappe fisse distinte.");
        }
    }
}

/// <summary>
/// Thrown when an itinerary's stop selection breaks a domain rule, such as duplicate or
/// unavailable fixed stops.
/// </summary>
public sealed class StopSelectionException(string message) : Exception(message);
