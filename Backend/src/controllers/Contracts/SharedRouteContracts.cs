namespace FYI.Controllers;

/// <summary>Ordered IDs only. The server derives every name and price from the published itinerary.</summary>
public sealed record CreateSharedRoute(Guid[]? ExperienceIds, Guid[]? PackageIds = null);

/// <summary>The public visitor projection plus the selections needed to reconstruct the visit and costs.</summary>
public sealed record SharedRouteSummary(ItineraryDetail Itinerary, IReadOnlyList<Guid> SelectedExperienceIds,
    IReadOnlyList<string> UnavailableExperiences, DateTime ExpiresAt, IReadOnlyList<Guid> SelectedPackageIds,
    IReadOnlyList<string> UnavailablePackages, decimal TotalPrice);
