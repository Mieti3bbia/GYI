using GYI.src.dataModels;

namespace FYI.Managers.Database;

/// <summary>Resolves individual and bundled experiences in visit order without making database calls.</summary>
internal sealed record VisitOptions(Itinerary Itinerary, IReadOnlyList<EconomicStopVariant> Variants)
{
    // A new selection must match in full. An existing link keeps only the last public names
    // of missing choices, even if an operator has since edited or deleted them.
    internal VisitSelection Select(Guid[] ids, Guid[] packageIds, SavedSelection? saved = null)
    {
        var available = Variants.ToDictionary(item => item.Id);
        var offers = Itinerary.Packages.ToDictionary(item => item.Id);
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
}
