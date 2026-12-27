using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;
using static FYI.Managers.Database.CatalogService;
using static FYI.Managers.Database.StopRows;

namespace FYI.Managers.Database;

/// <summary>
/// Maintains the ordered links and private stops of one route. The caller owns the transaction so a
/// failed validation also rolls back copied stops, proposal snapshots and changes to itinerary metadata.
/// </summary>
internal sealed class RouteService(NpgsqlTransaction transaction, Guid editor, Guid id)
{
    // Both proposal eligibility and route changes use directed adjacency, not just endpoint membership.
    internal const string SegmentExists = """
        EXISTS (SELECT 1 FROM fyi.itinerary_segments s WHERE s.itinerary_id = p.itinerary_id
                AND s.departure_stop_id = p.departure_stop_id AND s.arrival_stop_id = p.arrival_stop_id)
        """;

    internal static bool HasDuplicateStopIds(IEnumerable<DraftStopChange> stops)
    {
        var ids = new HashSet<Guid>();
        return stops.Any(stop => stop.StopId is Guid id && !ids.Add(id));
    }

    // Private copies have different primary keys. Equivalence is defined by name and location.
    private const string StopIdentity = "lower(btrim(s.name)), s.coordinatex, s.coordinatey";

    internal async Task<Guid[]> ReadOrderAsync(CancellationToken ct)
    {
        await using var command = transaction.Command("""
            SELECT array_agg(stop_id ORDER BY "order", id) FROM fyi.itinerary_stops WHERE itinerary_id = @id
            """);
        command.Parameters.AddWithValue("id", id);
        return await command.ExecuteScalarAsync(ct) as Guid[] ?? [];
    }

    internal async Task<ItineraryWriteResult> ValidateForPublicationAsync(CancellationToken ct)
    {
        var ids = await ReadOrderAsync(ct);
        if (ids.Distinct().Count() < 2) return ItineraryWriteResult.IncompleteItinerary;
        if (!await LockFixedStopsAsync(ids, ct)) return ItineraryWriteResult.UnavailableStops;
        if (!await HasDistinctStopsAsync(ids, ct)) return ItineraryWriteResult.IncompleteItinerary;

        return await CheckDuplicateAsync(ct, forPublication: true);
    }

    /// <summary>Validates existing links before allocating replacement rows, then swaps the entire route.</summary>
    internal async Task<ItineraryWriteResult> ReplaceAsync(DraftStopChange[] stops, CancellationToken ct,
        Guid? sourceId = null)
    {
        if (stops.Length < 2) return ItineraryWriteResult.IncompleteItinerary;

        var existingIds = stops.Where(stop => stop.StopId.HasValue).Select(stop => stop.StopId!.Value).ToArray();
        if (!await LockFixedStopsAsync(existingIds, ct, sourceId)) return ItineraryWriteResult.UnavailableStops;

        var stopIds = await ResolveStopIdsAsync(stops, sourceId, ct);
        if (!await HasDistinctStopsAsync(stopIds, ct)) return ItineraryWriteResult.DuplicateStops;

        await ReplaceLinksAsync(stopIds, ct);
        return ItineraryWriteResult.Saved;
    }

    private async Task<Guid[]> ResolveStopIdsAsync(DraftStopChange[] stops, Guid? sourceId, CancellationToken ct)
    {
        // Inline edits create a private row. Only unchanged private stops need copying from the source.
        var copies = sourceId.HasValue
            ? await CopyPrivateStopsAsync(sourceId.Value,
                stops.Where(stop => stop.Details is null).Select(stop => stop.StopId!.Value).ToArray(), ct)
            : null;

        var ids = new Guid[stops.Length];
        for (var index = 0; index < stops.Length; index++)
        {
            var stop = stops[index];
            if (stop.Details is { } details)
            {
                var saved = await InsertStopAsync(transaction.Connection!, transaction, id, editor, details, ct);
                ids[index] = saved.Id;
                continue;
            }

            var existing = stop.StopId!.Value;
            ids[index] = copies?.GetValueOrDefault(existing, existing) ?? existing;
        }
        return ids;
    }

    private async Task ReplaceLinksAsync(Guid[] stopIds, CancellationToken ct)
    {
        // The segment view must reflect the new order before checking which proposals became obsolete.
        await using var replaceStops = transaction.Command($"""
            DELETE FROM fyi.itinerary_stops WHERE itinerary_id = @id;
            INSERT INTO fyi.itinerary_stops (itinerary_id, stop_id, "order", created_by, created_at)
            SELECT @id, stop_id, position, @editor, CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            FROM unnest(@stops) WITH ORDINALITY AS links(stop_id, position);
            UPDATE fyi.economic_stop_proposal p SET status = 'obsolete'
            WHERE p.itinerary_id = @id AND p.status IN ('pending', 'approved')
              AND NOT {SegmentExists};
            DELETE FROM fyi.stop s
            WHERE s.draft_itinerary_id = @id
              AND NOT EXISTS (SELECT 1 FROM fyi.itinerary_stops links WHERE links.stop_id = s.id)
            """);
        replaceStops.Parameters.AddWithValue("id", id);
        replaceStops.Parameters.AddWithValue("editor", editor);
        replaceStops.Parameters.AddWithValue("stops", stopIds);
        await replaceStops.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Gives the new draft its own rows for private stops while preserving their stored details.</summary>
    private async Task<Dictionary<Guid, Guid>> CopyPrivateStopsAsync(Guid sourceId, Guid[] selectedIds,
        CancellationToken ct)
    {
        await using var command = transaction.Command("""
            WITH copies AS (
                SELECT s.*, gen_random_uuid() AS copy_id FROM fyi.stop s
                WHERE draft_itinerary_id = @source AND id = ANY(@stops)
            ), saved AS (
                INSERT INTO fyi.stop
                    (id, draft_itinerary_id, name, description, coordinatex, coordinatey,
                     municipality, province, source_url, cover_image_url, status, is_fixed, cap, price, week_schedule,
                     proposed_by, approved_by, created_at, approved_at)
                SELECT copy_id, @id, name, description, coordinatex, coordinatey,
                       municipality, province, source_url, cover_image_url, status, is_fixed, cap, price, week_schedule,
                       @editor, @editor, CURRENT_TIMESTAMP AT TIME ZONE 'UTC', CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
                FROM copies RETURNING id
            )
            SELECT copies.id, saved.id FROM copies JOIN saved ON saved.id = copies.copy_id
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("source", sourceId);
        command.Parameters.AddWithValue("stops", selectedIds);
        var copiedStops = new Dictionary<Guid, Guid>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            copiedStops.Add(reader.GetGuid(0), reader.GetGuid(1));
        return copiedStops;
    }

    private async Task<bool> LockFixedStopsAsync(Guid[] stopIds, CancellationToken ct, Guid? sourceId = null)
    {
        if (stopIds.Length == 0) return true;
        // Keep eligible catalog, target and source stops in place until the transaction commits.
        await using var command = transaction.Command($"""
            SELECT count(*) FROM (
                SELECT s.id FROM fyi.stop s
                WHERE s.id = ANY(@stops) AND ({ValidFixedStop})
                  AND (draft_itinerary_id IS NULL OR draft_itinerary_id = @id
                       OR (draft_itinerary_id = @source AND EXISTS (
                           SELECT 1 FROM fyi.itinerary_stops links
                           WHERE links.itinerary_id = @source AND links.stop_id = s.id
                       )))
                ORDER BY id FOR SHARE
            ) AS selected
            """);
        command.Parameters.AddWithValue("stops", stopIds);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("source", NpgsqlDbType.Uuid, (object?)sourceId ?? DBNull.Value);
        command.Parameters.AddWithValue("accepted", Accepted);
        return (long)(await command.ExecuteScalarAsync(ct))! == stopIds.Length;
    }

    private async Task<bool> HasDistinctStopsAsync(Guid[] stopIds, CancellationToken ct)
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
