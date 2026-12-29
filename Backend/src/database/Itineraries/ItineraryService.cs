using GYI.src.dataModels;
using GYI.src.enumerations;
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

    internal async Task<ItineraryWriteResult> SetRankingAsync(Guid departure, Guid arrival, bool enabled,
        CancellationToken ct)
    {
        if (await itinerary.LockAsync(ct) is null) return ItineraryWriteResult.NotFound;
        return await route.SetRankingAsync(departure, arrival, enabled, ct);
    }

    internal async Task<ItineraryWriteResult> CreateAsync(ItineraryFields fields, DraftStopChange[] stops,
        bool acceptsEconomicStops, Guid? sourceId, CancellationToken ct)
    {
        if (sourceId is Guid source && !await itinerary.LockSourceAsync(source, ct))
            return ItineraryWriteResult.NotFound;

        await itinerary.InsertAsync(fields, acceptsEconomicStops, ct);
        return await SavePrivateRouteAsync(stops, sourceId, ct);
    }

    internal async Task<ItineraryWriteResult> UpdatePrivateAsync(ItineraryStatus expectedStatus,
        DraftStopChange[] stops, ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct)
    {
        if (expectedStatus is not (ItineraryStatus.Pending or ItineraryStatus.Withdrawn))
            return ItineraryWriteResult.NotFound;
        var withdrawn = expectedStatus == ItineraryStatus.Withdrawn;
        // The conditional update obtains the itinerary lock before any stop links can change.
        if (!await itinerary.UpdateAsync(fields, withdrawn ? false : acceptsEconomicStops,
                withdrawn ? Withdrawn : Pending, revisedStatus: null, ct))
            return ItineraryWriteResult.NotFound;

        return await SavePrivateRouteAsync(stops, sourceId: null, ct);
    }

    private async Task<ItineraryWriteResult> SavePrivateRouteAsync(DraftStopChange[] stops, Guid? sourceId,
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
        if (!await itinerary.UpdateAsync(fieldsChanged ? fields : null, accepts, Confirmed, status, ct))
            return ItineraryWriteResult.NotFound;

        return requiresConfirmation ? await route.CheckDuplicateAsync(ct) : ItineraryWriteResult.Saved;
    }

    internal async Task<ItineraryWriteResult> WithdrawAsync(CancellationToken ct)
    {
        var current = await itinerary.LockAsync(ct);
        if (current is null) return ItineraryWriteResult.NotFound;
        if (current.Status != Confirmed) return ItineraryWriteResult.NotPublished;

        return await ChangePublicationAsync(transaction, editor, id, Confirmed, Withdrawn, accepts: false, ct);
    }

    internal async Task<ItineraryWriteResult> PublishAsync(bool republish, CancellationToken ct)
    {
        var current = await itinerary.LockAsync(ct);
        if (current is null) return ItineraryWriteResult.NotFound;
        // A stale draft confirmation must never undo a later withdrawal.
        if (republish && current.Status != Withdrawn) return ItineraryWriteResult.NotWithdrawn;
        if (!republish && current.Status == Confirmed) return ItineraryWriteResult.Saved;
        if (!republish && current.Status != Pending) return ItineraryWriteResult.NotFound;
        if (!current.HasPublicationFields)
            return ItineraryWriteResult.IncompleteItinerary;

        var result = await route.ValidateForPublicationAsync(ct);
        if (result != ItineraryWriteResult.Saved) return result;

        // Only a draft can carry an explicit preference for opening on publication.
        return await ChangePublicationAsync(transaction, editor, id, current.Status, Confirmed,
            accepts: !republish && current.AcceptsEconomicStops, ct);
    }

    internal Task<ItineraryWriteResult> DeleteAsync(CancellationToken ct) => itinerary.DeleteAsync(ct);
}
