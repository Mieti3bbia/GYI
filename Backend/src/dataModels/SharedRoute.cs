namespace GYI.src.dataModels;

/// <summary>Public reference for an anonymous selection, independent of any user session.</summary>
public sealed record RouteReference(Guid Reference, DateTime ExpiresAt);

/// <summary>Current public route and options. Selected IDs preserve the visitor's order within each segment.</summary>
public sealed record SharedRoute(Itinerary Itinerary, IReadOnlyList<EconomicStopVariant> Variants,
    IReadOnlyList<Guid> SelectedExperienceIds, IReadOnlyList<string> UnavailableExperiences, DateTime ExpiresAt);
