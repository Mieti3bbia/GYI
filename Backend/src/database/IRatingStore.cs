using GYI.src.dataModels;

namespace FYI.Managers.Database;

/// <summary>Public reads and writes use an anonymous session, moderation uses itinerary ownership.</summary>
public interface IRatingStore
{
    /// <summary>Reads public scores, visible comments and the current session's vote in one snapshot.</summary>
    Task<ExperienceRatings?> PublicAsync(Guid experienceId, Guid session, CancellationToken ct);

    /// <summary>Upserts the session's score and optional comment for an approved experience on a published route.</summary>
    Task<bool> SaveAsync(Guid experienceId, Guid session, int score, string? comment, CancellationToken ct);

    /// <summary>Allows the session to remove its vote even if the experience is no longer public.</summary>
    Task<bool> DeleteAsync(Guid experienceId, Guid session, CancellationToken ct);

    /// <summary>Includes hidden comments and moderation reasons for the owning editor.</summary>
    Task<ExperienceRatings?> ForEditorAsync(Guid editor, Guid itineraryId, Guid experienceId, CancellationToken ct);

    /// <summary>Moderates one version of a comment while keeping its score in the aggregate.</summary>
    Task<bool> HideAsync(Guid editor, Guid itineraryId, Guid experienceId, Guid commentId, string reason,
        CancellationToken ct);
}
