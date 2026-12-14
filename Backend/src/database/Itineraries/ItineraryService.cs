using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.CatalogService;

namespace FYI.Managers.Database;

/// <summary>
/// Executes one editor operation. Metadata, stop order and publication use the same locked
/// itinerary so the catalog cannot see a draft with only some of its changes applied.
/// </summary>
internal sealed partial class ItineraryService(NpgsqlTransaction transaction, Guid editor, Guid id)
{
    private readonly ItineraryWrite itinerary = new(transaction, editor, id);
    private readonly RouteService route = new(transaction, editor, id);

    internal async Task<ItineraryWriteResult> CreateAsync(ItineraryFields fields, DraftStopChange[] stops,
        bool acceptsEconomicStops, Guid? sourceId, CancellationToken ct)
    {
        if (sourceId is Guid source && !await itinerary.LockSourceAsync(source, ct))
            return ItineraryWriteResult.NotFound;

        await itinerary.InsertAsync(fields, acceptsEconomicStops, ct);
        return await SaveDraftRouteAsync(stops, sourceId, ct);
    }

    internal async Task<ItineraryWriteResult> UpdateDraftAsync(DraftStopChange[] stops, ItineraryFields? fields,
        bool? acceptsEconomicStops, CancellationToken ct)
    {
        // The conditional update obtains the itinerary lock before any stop links can change.
        if (!await itinerary.UpdateAsync(fields, acceptsEconomicStops, revisedStatus: null, ct))
            return ItineraryWriteResult.NotFound;

        return await SaveDraftRouteAsync(stops, sourceId: null, ct);
    }

    private async Task<ItineraryWriteResult> SaveDraftRouteAsync(DraftStopChange[] stops, Guid? sourceId,
        CancellationToken ct)
    {
        var result = await route.ReplaceAsync(stops, ct, sourceId);
        return result == ItineraryWriteResult.Saved ? await route.CheckDuplicateAsync(ct) : result;
    }

    internal async Task<ItineraryWriteResult> ReviseAsync(DraftStopChange[] stops, ItineraryFields? fields,
        bool? acceptsEconomicStops, CancellationToken ct)
    {
        var current = await itinerary.LockAsync(ct);
        if (current is null) return ItineraryWriteResult.NotFound;
        if (current.Status != Confirmed) return ItineraryWriteResult.NotPublished;

        // A published revision can link new stops but cannot edit an existing stop in place.
        if (stops.Any(stop => stop.StopId.HasValue && stop.Details is not null))
            return ItineraryWriteResult.InvalidRevision;

        var originalOrder = await route.ReadOrderAsync(ct);
        var routeChanged = !stops.Select(stop => stop.StopId).SequenceEqual(originalOrder.Select(id => (Guid?)id));
        var fieldsChanged = fields is not null && !current.Matches(fields);
        var requiresConfirmation = routeChanged || fieldsChanged;
        if (!requiresConfirmation && acceptsEconomicStops is null)
            return ItineraryWriteResult.InvalidRevision;

        if (routeChanged)
        {
            var result = await route.ReplaceAsync(stops, ct);
            if (result != ItineraryWriteResult.Saved) return result;
        }

        // A participation-only operation stays public. A new route closes participation unless the
        // editor explicitly selects a preference for its next publication.
        var accepts = acceptsEconomicStops ?? (!routeChanged && current.AcceptsEconomicStops);
        var status = requiresConfirmation ? Pending : Confirmed;
        if (!await itinerary.UpdateAsync(fieldsChanged ? fields : null, accepts, status, ct))
            return ItineraryWriteResult.NotFound;

        return requiresConfirmation ? await route.CheckDuplicateAsync(ct) : ItineraryWriteResult.Saved;
    }

    internal async Task<ItineraryWriteResult> ConfirmAsync(CancellationToken ct)
    {
        var current = await itinerary.LockAsync(ct);
        if (current is null || current.Status is not (Pending or Confirmed)) return ItineraryWriteResult.NotFound;
        if (current.Status == Confirmed) return ItineraryWriteResult.Saved;
        if (!current.HasPublicationFields)
            return ItineraryWriteResult.IncompleteItinerary;

        var result = await route.ValidateForPublicationAsync(ct);
        if (result != ItineraryWriteResult.Saved) return result;

        return await CatalogService.PublishAsync(transaction, editor, id, ct);
    }

    internal Task<ItineraryWriteResult> DeleteAsync(CancellationToken ct) => itinerary.DeleteAsync(ct);
}
