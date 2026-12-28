using System.Text.Json.Serialization;
using GYI.src.dataModels;

namespace FYI.Controllers;

/// <summary>Only the live summary reads planned visits. A share stores the selection and revisions alone.</summary>
public sealed record CreateSharedRoute(Guid[]? ExperienceIds, Guid[]? PackageIds = null, int[]? PackageRevisions = null,
    PlannedVisitInput?[]? PlannedVisits = null);

/// <summary>ISO date and time at the venue, or an instant with an explicit offset. Null clears the date.</summary>
public sealed record PlannedVisitInput(Guid ExperienceId, [property: JsonRequired] string? PlannedAt);

/// <summary>The public visitor projection plus the selections needed to reconstruct the visit and costs.</summary>
public sealed record SharedRouteSummary(ItineraryDetail Itinerary, IReadOnlyList<Guid> SelectedExperienceIds,
    IReadOnlyList<string> UnavailableExperiences, DateTime ExpiresAt, IReadOnlyList<Guid> SelectedPackageIds,
    IReadOnlyList<string> UnavailablePackages, decimal TotalPrice,
    IReadOnlyList<PackageChange> ModifiedPackages)
{
    internal static SharedRouteSummary From(SharedRoute route)
    {
        var selection = route.Selection;
        return new(ItineraryDetail.ForVisitor(route.Itinerary, route.Variants),
            selection.Experiences.Select(item => item.Id).ToArray(),
            selection.UnavailableExperiences, route.ExpiresAt,
            selection.Packages.Select(item => item.Id).ToArray(),
            selection.UnavailablePackages, selection.TotalPrice, selection.ModifiedPackages);
    }
}
