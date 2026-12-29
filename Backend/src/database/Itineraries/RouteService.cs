using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;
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

    private readonly RouteIdentity identity = new(transaction, id);

    /// <summary>The owner lock prevents a route revision from replacing the leg during this write.</summary>
    internal async Task<ItineraryWriteResult> SetRankingAsync(Guid departure, Guid arrival, bool enabled,
        CancellationToken ct)
    {
        await using var command = transaction.Command("""
            INSERT INTO fyi.segment_ranking (itinerary_id, departure_stop_id, arrival_stop_id, enabled)
            SELECT itinerary_id, departure_stop_id, arrival_stop_id, @enabled
            FROM fyi.itinerary_segments
            WHERE itinerary_id = @id AND departure_stop_id = @departure AND arrival_stop_id = @arrival
            ON CONFLICT (itinerary_id, departure_stop_id, arrival_stop_id)
            DO UPDATE SET enabled = EXCLUDED.enabled
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("departure", departure);
        command.Parameters.AddWithValue("arrival", arrival);
        command.Parameters.AddWithValue("enabled", enabled);
        return await command.ExecuteNonQueryAsync(ct) == 1
            ? ItineraryWriteResult.Saved : ItineraryWriteResult.NotFound;
    }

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
        if (!await identity.HasDistinctStopsAsync(ids, ct)) return ItineraryWriteResult.IncompleteItinerary;

        return await identity.CheckDuplicateAsync(ct, forPublication: true);
    }

    /// <summary>Validates existing links before allocating replacement rows, then swaps the entire route.</summary>
    internal async Task<ItineraryWriteResult> ReplaceAsync(DraftStopChange[] stops, CancellationToken ct,
        Guid? sourceId = null)
    {
        if (stops.Length < 2) return ItineraryWriteResult.IncompleteItinerary;

        var existingIds = stops.Where(stop => stop.StopId.HasValue).Select(stop => stop.StopId!.Value).ToArray();
        if (!await LockFixedStopsAsync(existingIds, ct, sourceId)) return ItineraryWriteResult.UnavailableStops;

        var stopIds = await ResolveStopIdsAsync(stops, sourceId, ct);
        if (!await identity.HasDistinctStopsAsync(stopIds, ct)) return ItineraryWriteResult.DuplicateStops;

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
            DELETE FROM fyi.segment_ranking p WHERE p.itinerary_id = @id AND NOT {SegmentExists};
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

    internal Task<ItineraryWriteResult> CheckDuplicateAsync(CancellationToken ct) =>
        identity.CheckDuplicateAsync(ct);
}
