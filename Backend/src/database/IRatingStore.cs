using GYI.src.dataModels;

namespace FYI.Managers.Database;

/// <summary>Public reads and writes use an anonymous session, moderation uses itinerary ownership.</summary>
public interface IRatingStore
{
    Task<ExperienceRatings?> PublicAsync(Guid experienceId, Guid session, CancellationToken ct);
    Task<bool> SaveAsync(Guid experienceId, Guid session, int score, string? comment, CancellationToken ct);
    Task<bool> DeleteAsync(Guid experienceId, Guid session, CancellationToken ct);
    Task<ExperienceRatings?> ForEditorAsync(Guid editor, Guid itineraryId, Guid experienceId, CancellationToken ct);
    Task<bool> HideAsync(Guid editor, Guid itineraryId, Guid experienceId, Guid commentId, string reason,
        CancellationToken ct);
}
