using System.Globalization;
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
    private static readonly StringComparer TitleOrder = StringComparer.Create(CultureInfo.GetCultureInfo("it-IT"), true);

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
        var variants = new List<EconomicStopVariant>();
        var ranked = new List<RankedChoice>();
        while (await reader.ReadAsync(ct))
        {
            var variant = ReadRatedVariant(reader);
            if (Postgres.ReadNullable<bool>(reader, RatedVariantColumnCount + 1) == true)
                ranked.Add(new(variant, variants.Count, Postgres.ReadNullable<DateTime>(reader, RatedVariantColumnCount)));
            variants.Add(variant);
        }
        ApplyRankings(variants, ranked);
        return variants;
    }

    private sealed record RankedChoice(EconomicStopVariant Variant, int Index, DateTime? ApprovedAt);

    // Replace only the original slots of each ranked leg. Interleaved, unranked legs keep their exact
    // catalog order, and the approval timestamp stays out of the visitor contract.
    private static void ApplyRankings(List<EconomicStopVariant> variants, List<RankedChoice> ranked)
    {
        foreach (var leg in ranked.GroupBy(item => (item.Variant.DepartureStopId, item.Variant.ArrivalStopId)))
        {
            var ordered = leg.OrderByDescending(item => item.Variant.AverageScore)
                .ThenByDescending(item => item.Variant.RatingCount)
                .ThenBy(item => item.ApprovedAt ?? DateTime.MaxValue)
                .ThenBy(item => item.Variant.Name, TitleOrder)
                .ThenBy(item => item.Variant.Id)
                .ToArray();
            var index = 0;
            foreach (var slot in leg)
            {
                variants[slot.Index] = ordered[index].Variant with { Position = index + 1 };
                index++;
            }
        }
    }
}
