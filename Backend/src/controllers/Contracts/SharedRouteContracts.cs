using System.ComponentModel.DataAnnotations;

namespace FYI.Controllers;

/// <summary>Ordered IDs only. The server derives every name and price from the published itinerary.</summary>
public sealed record CreateSharedRoute([Required] Guid[] ExperienceIds);

/// <summary>The public visitor projection plus the selections needed to reconstruct the visit and costs.</summary>
public sealed record SharedRouteSummary(ItineraryDetail Itinerary, IReadOnlyList<Guid> SelectedExperienceIds,
    IReadOnlyList<string> UnavailableExperiences, DateTime ExpiresAt);
