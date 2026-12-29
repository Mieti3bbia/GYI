using System.Globalization;

namespace GYI.src.dataModels;

/// <summary>Builds one itinerary's public catalog, ranking only the directed segments enabled by the editor.</summary>
internal sealed class ExperienceRanking
{
    private static readonly StringComparer TitleOrder = StringComparer.Create(CultureInfo.GetCultureInfo("it-IT"), true);
    private readonly List<EconomicStopVariant> catalog = [];
    private readonly List<Candidate> candidates = [];

    /// <summary>The approval timestamp breaks ties but must stay out of the visitor response.</summary>
    private readonly record struct Candidate(EconomicStopVariant Variant, int CatalogIndex, DateTime? ApprovedAt);

    internal void Add(EconomicStopVariant variant, bool enabled, DateTime? approvedAt)
    {
        if (enabled) candidates.Add(new(variant, catalog.Count, approvedAt));
        catalog.Add(variant);
    }

    /// <summary>Fill each leg's original slots so interleaved experiences on other legs stay in place.</summary>
    internal IReadOnlyList<EconomicStopVariant> Build()
    {
        foreach (var leg in candidates.GroupBy(item => (item.Variant.DepartureStopId, item.Variant.ArrivalStopId)))
        {
            var ordered = leg.OrderByDescending(item => item.Variant.AverageScore)
                .ThenByDescending(item => item.Variant.RatingCount)
                .ThenBy(item => item.ApprovedAt ?? DateTime.MaxValue)
                .ThenBy(item => item.Variant.Name, TitleOrder)
                .ThenBy(item => item.Variant.Id);

            foreach (var (position, (slot, choice)) in leg.Zip(ordered).Index())
                catalog[slot.CatalogIndex] = choice.Variant with { Position = position + 1 };
        }
        return catalog;
    }
}
