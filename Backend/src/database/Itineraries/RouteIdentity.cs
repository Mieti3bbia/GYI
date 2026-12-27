using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.CatalogService;

namespace FYI.Managers.Database;

/// <summary>Compares stop identities and ordered routes while holding the transaction's title lock.</summary>
internal sealed class RouteIdentity(NpgsqlTransaction transaction, Guid id)
{
    internal static bool HasDuplicateStopIds(IEnumerable<DraftStopChange> stops)
    {
        var ids = new HashSet<Guid>();
        return stops.Any(stop => stop.StopId is Guid id && !ids.Add(id));
    }

    // Private copies have different primary keys. Equivalence is defined by name and location.
    private const string StopIdentity = "lower(btrim(s.name)), s.coordinatex, s.coordinatey";

    internal async Task<bool> HasDistinctStopsAsync(Guid[] stopIds, CancellationToken ct)
    {
        await using var command = transaction.Command($"""
            SELECT count(DISTINCT ({StopIdentity}))
            FROM fyi.stop s WHERE s.id = ANY(@stops)
            """);
        command.Parameters.AddWithValue("stops", stopIds);
        return (long)(await command.ExecuteScalarAsync(ct))! == stopIds.Length;
    }

    /// <summary>Uses the whole visit sequence to distinguish routes that share a title.</summary>
    internal async Task<ItineraryWriteResult> CheckDuplicateAsync(CancellationToken ct, bool forPublication = false)
    {
        // The automatic suffix distinguishes drafts. Publication compares their titles without it.
        var titleKey = forPublication
            ? "regexp_replace(btrim(title), '([[:space:]]+[(]copia( [0-9]+)?[)])+$', '', 'i')"
            : "title";
        // Serialize equivalent writes so the comparison sees any itinerary committed while waiting.
        await using var titleLock = transaction.Command($"""
            SELECT pg_advisory_xact_lock(hashtextextended({titleKey}, 0))
            FROM fyi.itinerary WHERE id = @id
            """);
        titleLock.Parameters.AddWithValue("id", id);
        await titleLock.ExecuteNonQueryAsync(ct);

        await using var check = transaction.Command($"""
            WITH stop_orders AS (
                SELECT i.id, jsonb_agg(jsonb_build_array({StopIdentity})
                                      ORDER BY links."order", links.id) AS visits
                FROM fyi.itinerary i
                JOIN fyi.itinerary_stops links ON links.itinerary_id = i.id
                JOIN fyi.stop s ON s.id = links.stop_id
                WHERE {titleKey} = (SELECT {titleKey} FROM fyi.itinerary WHERE id = @id)
                  AND (i.id = @id OR NOT @forPublication OR i.status = @confirmed)
                GROUP BY i.id
            )
            SELECT EXISTS (
                SELECT 1 FROM stop_orders submitted
                JOIN stop_orders existing ON existing.visits = submitted.visits
                WHERE submitted.id = @id AND existing.id <> @id
            )
            """);
        check.Parameters.AddWithValue("id", id);
        check.Parameters.AddWithValue("forPublication", forPublication);
        check.Parameters.AddWithValue("confirmed", Confirmed);
        return await check.ExecuteScalarAsync(ct) is true
            ? ItineraryWriteResult.DuplicateItinerary
            : ItineraryWriteResult.Saved;
    }
}
