using GYI.src.dataModels;

namespace FYI.Managers.Database;

/// <summary>Original package details used to compare prices and identify newly bundled experiences.</summary>
internal sealed record PackageBaseline(int Revision, decimal Price, Guid[] Members);

/// <summary>Resolves individual and bundled experiences in visit order without making database calls.</summary>
internal sealed record VisitOptions(Itinerary Itinerary, IReadOnlyList<EconomicStopVariant> Variants,
    IReadOnlyDictionary<Guid, PackageBaseline> Baselines)
{
    // Reject invalid new choices. For existing links keep the last public names of missing choices.
    internal VisitSelection? Select(VisitRequest request, SavedSelection? saved = null)
    {
        if (saved is null && request.PackageRevisions is not null && Baselines.Count != request.PackageIds.Length)
            return null;

        var packages = SelectPackages(request.PackageIds, saved?.PackageNames);
        if (packages is null) return null;

        var available = Variants.ToDictionary(item => item.Id);
        var offers = packages.Ordered;
        var bundled = ReserveMembers(offers, available);
        if (bundled is null) return null;

        var selected = new List<EconomicStopVariant>(request.ExperienceIds.Length);
        var missing = new List<string>();
        foreach (var (index, id) in request.ExperienceIds.Index())
        {
            // An experience previously chosen individually can now be covered by the new price.
            if (packages.NewlyIncluded.Contains(id)) continue;
            if (available.Remove(id, out var item)) selected.Add(item);
            else if (saved is not null) missing.Add(saved.ExperienceNames[index]);
            else return null;
        }
        return new(selected, ExperiencePackage.ForVisitor(offers, bundled), missing, packages.Missing)
        {
            ModifiedPackages = packages.Changes,
            BundledExperiences = bundled
        };
    }

    // Reserve all members before considering individual choices. A partial package cannot be sold.
    private static List<EconomicStopVariant>? ReserveMembers(IEnumerable<ExperiencePackage> offers,
        Dictionary<Guid, EconomicStopVariant> available)
    {
        var bundled = new List<EconomicStopVariant>();
        foreach (var id in offers.SelectMany(offer => offer.ExperienceIds))
        {
            if (!available.Remove(id, out var item)) return null;
            bundled.Add(item);
        }
        return bundled;
    }

    private PackageSelection? SelectPackages(Guid[] ids, string[]? savedNames)
    {
        var offers = Itinerary.Packages.ToDictionary(item => item.Id);
        var selection = new PackageSelection(ids.Length);
        bool Modified((int Index, Guid Id) choice) => Baselines.TryGetValue(choice.Id, out var before)
            && offers.TryGetValue(choice.Id, out var current) && current.Revision != before.Revision;

        // Resolve replacements first for conflicts, but display packages in the visitor's original order.
        foreach (var (index, id) in ids.Index().OrderByDescending(Modified))
        {
            if (offers.TryGetValue(id, out var package) &&
                selection.TryAdd(index, package, Baselines.GetValueOrDefault(id))) continue;
            if (savedNames is null) return null;
            selection.Missing.Add(savedNames[index]);
        }
        return selection;
    }

    /// <summary>Reserves members once and keeps each accepted package in its original display slot.</summary>
    private sealed class PackageSelection(int count)
    {
        private readonly ExperiencePackage?[] slots = new ExperiencePackage?[count];
        private readonly HashSet<Guid> included = [];
        public ExperiencePackage[] Ordered => slots.OfType<ExperiencePackage>().ToArray();
        public HashSet<Guid> NewlyIncluded { get; } = [];
        public List<string> Missing { get; } = [];
        public List<PackageChange> Changes { get; } = [];

        public bool TryAdd(int index, ExperiencePackage package, PackageBaseline? previous)
        {
            if (included.Overlaps(package.ExperienceIds)) return false;
            slots[index] = package;
            included.UnionWith(package.ExperienceIds);
            if (previous is null || previous.Revision == package.Revision) return true;
            Changes.Add(new(package.Id, package.Name, previous.Revision, package.Revision, previous.Price, package.Price));
            NewlyIncluded.UnionWith(package.ExperienceIds.Except(previous.Members));
            return true;
        }
    }
}
