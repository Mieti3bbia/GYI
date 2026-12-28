using GYI.src.dataModels;

namespace FYI.Managers.Database;

internal sealed record PackageBaseline(int Revision, decimal Price, Guid[] Members);

/// <summary>Resolves individual and bundled experiences in visit order without making database calls.</summary>
internal sealed record VisitOptions(Itinerary Itinerary, IReadOnlyList<EconomicStopVariant> Variants,
    IReadOnlyDictionary<Guid, PackageBaseline> Baselines)
{
    // Reject invalid new choices. For existing links keep the last public names of missing choices.
    internal VisitSelection? Select(VisitRequest request, SavedSelection? saved = null)
    {
        var packages = SelectPackages(request.PackageIds, saved?.PackageNames);
        if (packages is null) return null;

        var available = Variants.ToDictionary(item => item.Id);
        var selected = new List<EconomicStopVariant>();
        var missing = new List<string>();
        for (var index = 0; index < request.ExperienceIds.Length; index++)
        {
            var id = request.ExperienceIds[index];
            // An experience previously chosen individually can now be covered by the new price.
            if (packages.NewlyIncluded.Contains(id)) continue;
            if (!packages.Included.Contains(id) && available.Remove(id, out var item))
                selected.Add(item);
            else if (saved is not null) missing.Add(saved.ExperienceNames[index]);
            else return null;
        }
        var offers = packages.Ordered;
        var bundled = new List<EconomicStopVariant>();
        foreach (var id in offers.SelectMany(offer => offer.ExperienceIds))
        {
            if (!available.TryGetValue(id, out var item)) return null;
            bundled.Add(item);
        }
        return new(selected, offers, missing, packages.Missing)
        {
            ModifiedPackages = packages.Changes, BundledExperiences = bundled
        };
    }

    private PackageSelection? SelectPackages(Guid[] ids, string[]? savedNames)
    {
        var offers = Itinerary.Packages.ToDictionary(item => item.Id);
        var selection = new PackageSelection(ids.Length);
        bool Modified(int index) => Baselines.TryGetValue(ids[index], out var before)
            && offers.TryGetValue(ids[index], out var current) && current.Revision != before.Revision;

        // Resolve replacements first for conflicts, but display packages in the visitor's original order.
        foreach (var index in Enumerable.Range(0, ids.Length).OrderByDescending(Modified))
        {
            var id = ids[index];
            if (!offers.TryGetValue(id, out var package) || selection.Included.Overlaps(package.ExperienceIds))
            {
                if (savedNames is null) return null;
                selection.Missing.Add(savedNames[index]);
                continue;
            }
            selection.Add(index, package, Baselines.GetValueOrDefault(id));
        }
        return selection;
    }

    private sealed class PackageSelection(int count)
    {
        private readonly ExperiencePackage?[] slots = new ExperiencePackage?[count];
        public ExperiencePackage[] Ordered => slots.OfType<ExperiencePackage>().ToArray();
        public HashSet<Guid> Included { get; } = [];
        public HashSet<Guid> NewlyIncluded { get; } = [];
        public List<string> Missing { get; } = [];
        public List<PackageChange> Changes { get; } = [];

        public void Add(int index, ExperiencePackage package, PackageBaseline? previous)
        {
            slots[index] = package;
            Included.UnionWith(package.ExperienceIds);
            if (previous is null || previous.Revision == package.Revision) return;
            Changes.Add(new(package.Id, package.Name, previous.Revision, package.Revision, previous.Price, package.Price));
            NewlyIncluded.UnionWith(package.ExperienceIds.Except(previous.Members));
        }
    }
}
