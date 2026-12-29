using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>One snapshot for the counters, the current visitor's vote and the visible comments.</summary>
internal static class RatingRows
{
    // All current views count every score, including votes without a visible comment.
    internal const string SummaryColumns = "ratings.average_score, ratings.rating_count";
    internal const string SummaryJoin = """
        CROSS JOIN LATERAL (
            SELECT round(avg(v.score), 1) AS average_score, count(*)::int AS rating_count
            FROM fyi.experience_rating v WHERE v.experience_id = p.id
        ) ratings
        """;

    internal const string OwnedExperience = "i.id = @itinerary AND i.created_by = @editor";
    private const string Experience = $"""
        FROM fyi.economic_stop_proposal p
        JOIN fyi.itinerary i ON i.id = p.itinerary_id
        {SummaryJoin}
        """;
    private const string Order = "ORDER BY r.updated_at DESC, r.comment_id";

    // Redact the text even for its author. Only the author's own row can be returned without text.
    internal const string ForVisitor = $"""
        SELECT {SummaryColumns}, r.score, r.updated_at,
               CASE WHEN r.hidden_at IS NULL THEN r.comment END AS comment,
               r.session_id = @session AS mine, r.hidden_at IS NOT NULL AS hidden,
               NULL::uuid AS comment_id, NULL::text AS hidden_reason
        {Experience}
        LEFT JOIN fyi.experience_rating r ON r.experience_id = p.id AND
            (r.session_id = @session OR (r.comment IS NOT NULL AND r.hidden_at IS NULL))
        WHERE p.id = @experience AND {ExperienceService.PublicExperience}
        {Order}
        """;

    // The moderation queue has comment identifiers, but no access to anonymous session identifiers.
    internal const string ForEditor = $"""
        SELECT {SummaryColumns}, r.score, r.updated_at, r.comment,
               false AS mine, r.hidden_at IS NOT NULL AS hidden, r.comment_id, r.hidden_reason
        {Experience}
        LEFT JOIN fyi.experience_rating r ON r.experience_id = p.id AND r.comment IS NOT NULL
        WHERE p.id = @experience AND {OwnedExperience}
        {Order}
        """;

    internal static async Task<ExperienceRatings?> ReadAsync(NpgsqlCommand command, CancellationToken ct)
    {
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        var average = ReadNullable<decimal>(reader, 0);
        var count = reader.GetInt32(1);
        var comments = new List<RatingComment>();
        PersonalRating? mine = null;
        do
        {
            // The left join preserves the summary even if every comment is hidden or absent.
            if (reader.IsDBNull(2)) continue;
            var score = reader.GetInt16(2);
            var comment = ReadText(reader, 4);
            if (reader.GetBoolean(5)) mine = new(score, comment, reader.GetBoolean(6));
            if (comment is not null)
                comments.Add(new(score, comment, reader.GetDateTime(3), ReadNullable<Guid>(reader, 7), ReadText(reader, 8)));
        } while (await reader.ReadAsync(ct));
        return new(average, count, mine, comments);
    }
}
