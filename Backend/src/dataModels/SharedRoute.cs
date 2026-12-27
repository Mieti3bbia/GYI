namespace GYI.src.dataModels;

/// <summary>Public reference for an anonymous selection, independent of any user session.</summary>
public sealed record RouteReference(Guid Reference, DateTime ExpiresAt);

/// <summary>Current public route and options. Selected IDs preserve the visitor's order within each segment.</summary>
public sealed record SharedRoute(Itinerary Itinerary, IReadOnlyList<EconomicStopVariant> Variants,
    VisitSelection Selection, DateTime ExpiresAt);

/// <summary>Each package counts once. Its members describe the visit, they aren't separate charges.</summary>
public sealed record VisitSelection(IReadOnlyList<EconomicStopVariant> Experiences,
    IReadOnlyList<ExperiencePackage> Packages, IReadOnlyList<string> UnavailableExperiences,
    IReadOnlyList<string> UnavailablePackages)
{
    public decimal TotalPrice => Experiences.Sum(item => item.Price) + Packages.Sum(item => item.Price);
}
