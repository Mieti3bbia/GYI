using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Identifiers and names are paired by position when a selection is saved.</summary>
internal sealed record SavedSelection(Guid ItineraryId, string Status, Guid[] Ids, string[] Names,
    Guid[] PackageIds, string[] PackageNames, int[] PackageRevisions, DateTime ExpiresAt);

/// <summary>Resolves a valid reference using the same public catalog and approved experiences as browsing.</summary>
internal static class ShareService
{
    internal static async Task<VisitSelection?> PreviewAsync(NpgsqlTransaction tx, Guid id, Guid[] ids,
        Guid[] packageIds, int[]? revisions, CancellationToken ct)
    {
        var options = await LoadAsync(tx, id, ct);
        if (options is null) return null;
        var baselines = await SharedRouteRows.ReadBaselinesAsync(tx, id, packageIds, revisions, ct);
        if (revisions is not null && baselines.Count != packageIds.Length) return null;
        return options.Select(ids, packageIds, baselines);
    }

    internal static async Task<(SharedRouteStatus Status, SharedRoute? Route)> ResolveAsync(
        NpgsqlTransaction transaction, SavedSelection selection, CancellationToken ct)
    {
        if (selection.Status.Equals(CatalogService.Withdrawn, StringComparison.OrdinalIgnoreCase))
            return (SharedRouteStatus.Withdrawn, null);
        if (selection.Status != CatalogService.Confirmed) return (SharedRouteStatus.Unpublished, null);

        var options = await LoadAsync(transaction, selection.ItineraryId, ct);
        if (options is null) return (SharedRouteStatus.Invalid, null);
        var baselines = await SharedRouteRows.ReadBaselinesAsync(transaction, selection.ItineraryId,
            selection.PackageIds, selection.PackageRevisions, ct);
        var choices = options.Select(selection.Ids, selection.PackageIds, baselines, selection)!;
        return (SharedRouteStatus.Available, new(options.Itinerary, options.Variants, choices, selection.ExpiresAt));
    }

    private static async Task<VisitOptions?> LoadAsync(NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        var connection = tx.Connection!;
        var itinerary = await CatalogService.ReadDetailAsync(connection, tx, editor: null, id, ct);
        if (itinerary is null) return null;
        var variants = await ExperienceService.ReadPublicVariantsAsync(connection, tx, id, ct);
        return new(itinerary, variants);
    }
}
