using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Identifiers and names are paired by position when a selection is saved.</summary>
internal sealed record SavedSelection(Guid ItineraryId, string Status, Guid[] Ids, string[] Names, DateTime ExpiresAt);

/// <summary>Resolves a valid reference using the same public catalog and approved experiences as browsing.</summary>
internal static class ShareService
{
    internal static async Task<(SharedRouteStatus Status, SharedRoute? Route)> ResolveAsync(
        NpgsqlTransaction transaction, SavedSelection selection, CancellationToken ct)
    {
        if (selection.Status.Equals(CatalogService.Withdrawn, StringComparison.OrdinalIgnoreCase))
            return (SharedRouteStatus.Withdrawn, null);
        if (selection.Status != CatalogService.Confirmed) return (SharedRouteStatus.Unpublished, null);

        var connection = transaction.Connection!;
        var itinerary = await CatalogService.ReadDetailAsync(connection, transaction, editor: null,
            selection.ItineraryId, ct);
        if (itinerary is null) return (SharedRouteStatus.Invalid, null);

        var variants = await ExperienceService.ReadPublicVariantsAsync(connection, transaction, itinerary.Id, ct);
        var (selected, unavailable) = ExperienceService.ResolveSelection(variants, selection.Ids, selection.Names);
        return (SharedRouteStatus.Available, new(itinerary, variants, selected, unavailable, selection.ExpiresAt));
    }
}
