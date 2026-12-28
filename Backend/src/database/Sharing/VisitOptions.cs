using GYI.src.dataModels;

namespace FYI.Managers.Database;

internal sealed record PackageBaseline(int Revision, decimal Price, Guid[] Members);

/// <summary>Resolves individual and bundled experiences in visit order without making database calls.</summary>
internal sealed record VisitOptions(Itinerary Itinerary, IReadOnlyList<EconomicStopVariant> Variants)
{
    // Reject invalid new choices. For existing links keep the last public names of missing choices.
    internal VisitSelection? Select(Guid[] ids, Guid[] packageIds, IReadOnlyDictionary<Guid, PackageBaseline> previous,
        SavedSelection? saved = null)
    {
        var available = Variants.ToDictionary(item => item.Id);
        var offers = Itinerary.Packages.ToDictionary(item => item.Id);
        var used = new HashSet<Guid>();
        var newlyIncluded = new HashSet<Guid>();
        var selected = new List<EconomicStopVariant>();
        var selectedPackages = new Dictionary<Guid, ExperiencePackage>();
        var missing = new List<string>();
        var missingPackages = new List<string>();
        var changes = new List<PackageChange>();

        bool Modified(Guid id) => previous.TryGetValue(id, out var before)
            && offers.TryGetValue(id, out var current) && current.Revision != before.Revision;

        // A replacement takes priority over an overlapping choice. Keep the original display order.
        foreach (var index in Enumerable.Range(0, packageIds.Length).OrderByDescending(i => Modified(packageIds[i])))
        {
            var id = packageIds[index];
            if (!offers.TryGetValue(id, out var package) || used.Overlaps(package.ExperienceIds))
            {
                if (saved is null) return null;
                missingPackages.Add(saved.PackageNames[index]);
                continue;
            }

            selectedPackages.Add(id, package);
            used.UnionWith(package.ExperienceIds);
            if (!Modified(id)) continue;
            var old = previous[id];
            changes.Add(new(id, package.Name, old.Revision, package.Revision, old.Price, package.Price));
            newlyIncluded.UnionWith(package.ExperienceIds.Except(old.Members));
        }

        for (var index = 0; index < ids.Length; index++)
        {
            // An experience previously chosen individually can now be covered by the new price.
            if (newlyIncluded.Contains(ids[index])) continue;
            if (available.TryGetValue(ids[index], out var item) && used.Add(item.Id))
                selected.Add(item);
            else if (saved is not null) missing.Add(saved.Names[index]);
            else return null;
        }
        var ordered = packageIds.Where(selectedPackages.ContainsKey).Select(id => selectedPackages[id]).ToArray();
        return new(selected, ordered, missing, missingPackages) { ModifiedPackages = changes };
    }
}
