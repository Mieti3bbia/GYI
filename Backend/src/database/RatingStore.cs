using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;

namespace FYI.Managers.Database;

public sealed class RatingStore(NpgsqlDataSource dataSource) : IRatingStore
{
    public async Task<ExperienceRatings?> PublicAsync(Guid experienceId, Guid session, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(RatingRows.ForVisitor);
        command.Parameters.AddWithValue("experience", experienceId);
        command.Parameters.AddWithValue("session", session);
        return await RatingRows.ReadAsync(command, ct);
    }

    public async Task<ExperienceRatings?> ForEditorAsync(Guid editor, Guid itineraryId, Guid experienceId,
        CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(RatingRows.ForEditor);
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("itinerary", itineraryId);
        command.Parameters.AddWithValue("experience", experienceId);
        return await RatingRows.ReadAsync(command, ct);
    }

    public async Task<bool> SaveAsync(Guid experienceId, Guid session, int score, string? comment, CancellationToken ct)
    {
        // Lock the published itinerary and approved proposal until the upsert completes. A later score
        // change on the same text must neither restore a hidden comment nor invalidate its moderation.
        await using var command = dataSource.CreateCommand($"""
            INSERT INTO fyi.experience_rating AS r (experience_id, session_id, score, comment)
            SELECT p.id, @session, @score, @comment
            FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            WHERE p.id = @experience AND {ExperienceService.PublicExperience}
            FOR SHARE OF i, p
            ON CONFLICT (experience_id, session_id) DO UPDATE SET
                score = excluded.score, comment = excluded.comment, updated_at = now(),
                comment_id = CASE WHEN r.comment IS NOT DISTINCT FROM excluded.comment
                                  THEN r.comment_id ELSE excluded.comment_id END,
                hidden_by = CASE WHEN r.comment = excluded.comment THEN r.hidden_by END,
                hidden_at = CASE WHEN r.comment = excluded.comment THEN r.hidden_at END,
                hidden_reason = CASE WHEN r.comment = excluded.comment THEN r.hidden_reason END
            """);
        command.Parameters.AddWithValue("experience", experienceId);
        command.Parameters.AddWithValue("session", session);
        command.Parameters.AddWithValue("score", score);
        command.Parameters.AddWithValue("comment", NpgsqlDbType.Text, (object?)comment ?? DBNull.Value);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    // Removing one's vote is still possible after withdrawal, without disclosing the experience.
    public async Task<bool> DeleteAsync(Guid experienceId, Guid session, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            DELETE FROM fyi.experience_rating WHERE experience_id = @experience AND session_id = @session
            """);
        command.Parameters.AddWithValue("experience", experienceId);
        command.Parameters.AddWithValue("session", session);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> HideAsync(Guid editor, Guid itineraryId, Guid experienceId, Guid commentId,
        string reason, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            UPDATE fyi.experience_rating r
            SET hidden_at = now(), hidden_by = @editor, hidden_reason = @reason
            FROM fyi.economic_stop_proposal p JOIN fyi.itinerary i ON i.id = p.itinerary_id
            WHERE {RatingRows.OwnedExperience} AND p.id = @experience AND r.experience_id = p.id
              AND r.comment_id = @comment AND r.comment IS NOT NULL AND r.hidden_at IS NULL
            """);
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("itinerary", itineraryId);
        command.Parameters.AddWithValue("experience", experienceId);
        command.Parameters.AddWithValue("comment", commentId);
        command.Parameters.AddWithValue("reason", reason);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
