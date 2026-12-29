using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;

namespace FYI.Managers.Database;

/// <summary>Persists one vote per experience and anonymous session. Only the itinerary owner can hide comments.</summary>
public sealed class RatingStore(NpgsqlDataSource dataSource) : IRatingStore
{
    /// <inheritdoc />
    public async Task<ExperienceRatings?> PublicAsync(Guid experienceId, Guid session, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(RatingRows.ForVisitor);
        BindVisitor(command, experienceId, session);
        return await RatingRows.ReadAsync(command, ct);
    }

    /// <inheritdoc />
    public async Task<ExperienceRatings?> ForEditorAsync(Guid editor, Guid itineraryId, Guid experienceId,
        CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(RatingRows.ForEditor);
        BindEditor(command, editor, itineraryId, experienceId);
        return await RatingRows.ReadAsync(command, ct);
    }

    /// <inheritdoc />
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
        BindVisitor(command, experienceId, session);
        command.Parameters.AddWithValue("score", score);
        command.AddNullable("comment", NpgsqlDbType.Text, comment);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(Guid experienceId, Guid session, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            DELETE FROM fyi.experience_rating WHERE experience_id = @experience AND session_id = @session
            """);
        BindVisitor(command, experienceId, session);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <inheritdoc />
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
        BindEditor(command, editor, itineraryId, experienceId);
        command.Parameters.AddWithValue("comment", commentId);
        command.Parameters.AddWithValue("reason", reason);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    private static void BindVisitor(NpgsqlCommand command, Guid experienceId, Guid session)
    {
        command.Parameters.AddWithValue("experience", experienceId);
        command.Parameters.AddWithValue("session", session);
    }

    private static void BindEditor(NpgsqlCommand command, Guid editor, Guid itineraryId, Guid experienceId)
    {
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("itinerary", itineraryId);
        command.Parameters.AddWithValue("experience", experienceId);
    }
}
