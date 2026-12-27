using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Identifiers and names are paired by position when a selection is saved.</summary>
internal sealed record SavedSelection(Guid ItineraryId, string Status, Guid[] Ids, string[] Names,
    Guid[] PackageIds, string[] PackageNames, DateTime ExpiresAt);

/// <summary>Resolves a valid reference using the same public catalog and approved experiences as browsing.</summary>
internal static class ShareService
{
    internal static async Task<VisitSelection?> PreviewAsync(NpgsqlTransaction tx, Guid id, Guid[] ids,
        Guid[] packageIds, CancellationToken ct)
    {
        var route = await CatalogService.ReadDetailAsync(tx.Connection!, tx, editor: null, id, ct);
        if (route is null) return null;
        var variants = await ExperienceService.ReadPublicVariantsAsync(tx.Connection!, tx, id, ct);
        var selection = Select(variants, route.Packages, ids, packageIds);
        return selection.Experiences.Count == ids.Length && selection.Packages.Count == packageIds.Length
            ? selection : null;
    }

    // A new selection must match in full. An existing link keeps only the last public names
    // of missing choices, even if an operator has since edited or deleted them.
    private static VisitSelection Select(IReadOnlyList<EconomicStopVariant> variants,
        IReadOnlyList<ExperiencePackage> packages, Guid[] ids, Guid[] packageIds, SavedSelection? saved = null)
    {
        var available = variants.ToDictionary(item => item.Id);
        var offers = packages.ToDictionary(item => item.Id);
        var used = new HashSet<Guid>();
        var selected = new List<EconomicStopVariant>();
        var selectedPackages = new List<ExperiencePackage>();
        var missing = new List<string>();
        var missingPackages = new List<string>();
        for (var index = 0; index < ids.Length; index++)
        {
            if (available.TryGetValue(ids[index], out var item) && used.Add(item.Id))
                selected.Add(item);
            else if (saved is not null) missing.Add(saved.Names[index]);
        }
        for (var index = 0; index < packageIds.Length; index++)
        {
            if (offers.TryGetValue(packageIds[index], out var package) && !used.Overlaps(package.ExperienceIds))
            {
                selectedPackages.Add(package);
                used.UnionWith(package.ExperienceIds);
            }
            else if (saved is not null) missingPackages.Add(saved.PackageNames[index]);
        }
        return new(selected, selectedPackages, missing, missingPackages);
    }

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
        var choices = Select(variants, itinerary.Packages, selection.Ids, selection.PackageIds, selection);
        return (SharedRouteStatus.Available, new(itinerary, variants, choices, selection.ExpiresAt));
    }
}
