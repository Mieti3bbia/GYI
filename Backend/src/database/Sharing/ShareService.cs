using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

internal sealed record VisitRequest(Guid[] ExperienceIds, Guid[] PackageIds, int[]? PackageRevisions);

/// <summary>Names are paired with the original IDs by position, even after an offer disappears.</summary>
internal sealed record SavedSelection(Guid ItineraryId, string Status, VisitRequest Request,
    string[] ExperienceNames, string[] PackageNames, DateTime ExpiresAt);

/// <summary>Resolves a valid reference using the same public catalog and approved experiences as browsing.</summary>
internal static class ShareService
{
    internal static async Task<VisitSelection?> PreviewAsync(NpgsqlTransaction tx, Guid id, VisitRequest request,
        CancellationToken ct)
    {
        var options = await LoadAsync(tx, id, request, ct);
        if (options is null) return null;
        if (request.PackageRevisions is not null && options.Baselines.Count != request.PackageIds.Length) return null;
        return options.Select(request);
    }

    internal static async Task<(SharedRouteStatus Status, SharedRoute? Route)> ResolveAsync(
        NpgsqlTransaction transaction, SavedSelection selection, CancellationToken ct)
    {
        if (selection.Status.Equals(CatalogService.Withdrawn, StringComparison.OrdinalIgnoreCase))
            return (SharedRouteStatus.Withdrawn, null);
        if (selection.Status != CatalogService.Confirmed) return (SharedRouteStatus.Unpublished, null);

        var options = await LoadAsync(transaction, selection.ItineraryId, selection.Request, ct);
        if (options is null) return (SharedRouteStatus.Invalid, null);
        var choices = options.Select(selection.Request, selection);
        if (choices is null) return (SharedRouteStatus.Invalid, null);
        return (SharedRouteStatus.Available, new(options.Itinerary, options.Variants, choices, selection.ExpiresAt));
    }

    private static async Task<VisitOptions?> LoadAsync(NpgsqlTransaction tx, Guid id, VisitRequest request,
        CancellationToken ct)
    {
        var connection = tx.Connection!;
        var itinerary = await CatalogService.ReadDetailAsync(connection, tx, editor: null, id, ct);
        if (itinerary is null) return null;
        var variants = await ExperienceService.ReadPublicVariantsAsync(connection, tx, id, ct);
        var baselines = await SharedRouteRows.ReadBaselinesAsync(tx, id, request.PackageIds, request.PackageRevisions, ct);
        return new(itinerary, variants, baselines);
    }
}
