using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.ProposalRows;

namespace FYI.Managers.Database;

/// <summary>One eligibility rule for browsing the catalog, saving a reference and reopening it.</summary>
internal static class ExperienceService
{
    // Closing participation affects new submissions. Approved experiences remain public on existing segments.
    internal const string Selectable = "p.status = 'approved' AND " + RouteService.SegmentExists;
    internal const string PublicExperience = CatalogService.Published + " AND " + Selectable;

    /// <summary>Eligibility is identical in an interactive plan and when reopening a shared link.</summary>
    internal static async Task<IReadOnlyList<EconomicStopVariant>> ReadPublicVariantsAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid id, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"""
            SELECT {RatedVariantColumns}, p.reviewed_at, r.enabled
            FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            LEFT JOIN fyi.segment_ranking r USING (itinerary_id, departure_stop_id, arrival_stop_id)
            {RatingRows.SummaryJoin}
            WHERE i.id = @id AND {PublicExperience}
            ORDER BY p.created_at, p.id
            """, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        const int approvalColumn = RatedVariantColumnCount;
        const int rankingColumn = approvalColumn + 1;
        var ranking = new ExperienceRanking();
        while (await reader.ReadAsync(ct))
        {
            var variant = ReadRatedVariant(reader);
            var enabled = Postgres.ReadNullable<bool>(reader, rankingColumn) == true;
            var approvedAt = enabled ? Postgres.ReadNullable<DateTime>(reader, approvalColumn) : null;
            ranking.Add(variant, enabled, approvedAt);
        }
        return ranking.Build();
    }
}
