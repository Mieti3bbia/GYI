using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

public sealed class RatingStore(NpgsqlDataSource dataSource) : IRatingStore
{
    private const string PublicExperience = CatalogService.Published + " AND " + ExperienceService.Selectable;
    private const string OwnedExperience = "i.id = @itinerary AND i.created_by = @editor";

    public Task<ExperienceRatings?> PublicAsync(Guid experienceId, Guid session, CancellationToken ct) =>
        ReadAsync(experienceId, session, null, null, ct);

    public Task<ExperienceRatings?> ForEditorAsync(Guid editor, Guid itineraryId, Guid experienceId, CancellationToken ct) =>
        ReadAsync(experienceId, null, editor, itineraryId, ct);

    // One snapshot for the counters, the current visitor's vote and the visible comments.
    // The editor never sees session identifiers. The public query redacts hidden text even for its author.
    private async Task<ExperienceRatings?> ReadAsync(Guid experienceId, Guid? session, Guid? editor,
        Guid? itineraryId, CancellationToken ct)
    {
        var moderation = editor.HasValue;
        var scope = moderation ? OwnedExperience : PublicExperience;
        await using var command = dataSource.CreateCommand($"""
            SELECT ratings.average_score, ratings.rating_count, r.score, r.updated_at,
                   r.session_id = @session AS mine, r.hidden_at IS NOT NULL AS hidden,
                   CASE WHEN @moderation OR r.hidden_at IS NULL THEN r.comment END,
                   CASE WHEN @moderation THEN r.comment_id END,
                   CASE WHEN @moderation THEN r.hidden_reason END
            FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            {ProposalRows.RatingSummary}
            LEFT JOIN fyi.experience_rating r ON r.experience_id = p.id AND
                (r.session_id = @session OR (r.comment IS NOT NULL AND (@moderation OR r.hidden_at IS NULL)))
            WHERE p.id = @experience AND {scope}
            ORDER BY r.updated_at DESC, r.comment_id
            """);
        command.Parameters.AddWithValue("experience", experienceId);
        command.Parameters.AddWithValue("moderation", moderation);
        command.Parameters.AddWithValue("session", NpgsqlDbType.Uuid, (object?)session ?? DBNull.Value);
        if (moderation)
        {
            command.Parameters.AddWithValue("editor", editor!.Value);
            command.Parameters.AddWithValue("itinerary", itineraryId!.Value);
        }

        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var average = ReadNullable<decimal>(reader, 0);
        var count = reader.GetInt32(1);
        var comments = new List<RatingComment>();
        PersonalRating? mine = null;
        do
        {
            if (reader.IsDBNull(2)) continue;
            var score = reader.GetInt16(2);
            var comment = ReadText(reader, 6);
            if (!moderation && reader.GetBoolean(4))
                mine = new(score, comment, reader.GetBoolean(5));
            if (comment is not null)
                comments.Add(new(score, comment, reader.GetDateTime(3), ReadNullable<Guid>(reader, 7), ReadText(reader, 8)));
        } while (await reader.ReadAsync(ct));
        return new(average, count, mine, comments);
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
            WHERE p.id = @experience AND {PublicExperience}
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
            WHERE {OwnedExperience} AND p.id = @experience AND r.experience_id = p.id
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
