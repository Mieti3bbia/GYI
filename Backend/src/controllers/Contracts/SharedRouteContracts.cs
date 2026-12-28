using GYI.src.dataModels;

namespace FYI.Controllers;

/// <summary>Optional original revisions follow package ID order. Clients never supply prices.</summary>
public sealed record CreateSharedRoute(Guid[]? ExperienceIds, Guid[]? PackageIds = null, int[]? PackageRevisions = null);

/// <summary>The public visitor projection plus the selections needed to reconstruct the visit and costs.</summary>
public sealed record SharedRouteSummary(ItineraryDetail Itinerary, IReadOnlyList<Guid> SelectedExperienceIds,
    IReadOnlyList<string> UnavailableExperiences, DateTime ExpiresAt, IReadOnlyList<Guid> SelectedPackageIds,
    IReadOnlyList<string> UnavailablePackages, decimal TotalPrice,
    IReadOnlyList<PackageChange> ModifiedPackages);
