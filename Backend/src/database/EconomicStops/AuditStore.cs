using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;
using static FYI.Managers.Database.Postgres;
using static FYI.Managers.Database.ProposalRows;

namespace FYI.Managers.Database;

/// <summary>
/// The current decision lives on the proposal. The archive trigger captures the previous version
/// on every state change, including revisions, removals and withdrawals outside moderation.
/// </summary>
internal static class AuditStore
{
    /// <summary>Only the owner may read the snapshots, even when the itinerary is no longer open.</summary>
    internal static async Task<IReadOnlyList<EconomicStopProposalHistoryEntry>?> GetHistoryAsync(
        NpgsqlDataSource dataSource, Guid actor, Guid proposalId, CancellationToken ct)
    {
        // Project the live row and the archived JSON through the same proposal record shape.
        await using var command = dataSource.CreateCommand($"""
            WITH owned AS (
                SELECT p.* FROM fyi.economic_stop_proposal p
                WHERE p.id = @proposal AND p.operator_id = @actor
            ), versions AS (
                SELECT NULL::bigint AS event_id, to_jsonb(owned) AS snapshot FROM owned
                UNION ALL
                SELECT h.id, h.snapshot FROM fyi.economic_stop_proposal_history h
                JOIN owned ON owned.id = h.proposal_id
            )
            SELECT {VariantColumns}, p.departure_name, p.arrival_name, p.status, p.revision,
                   p.updated_at, p.rejection_reason
            FROM versions v
            CROSS JOIN LATERAL jsonb_populate_record(NULL::fyi.economic_stop_proposal, v.snapshot) p
            ORDER BY p.updated_at DESC, v.event_id DESC NULLS FIRST
            """);
        command.Parameters.AddWithValue("proposal", proposalId);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var history = new List<EconomicStopProposalHistoryEntry>();
        const int offset = VariantColumnCount;
        while (await reader.ReadAsync(ct))
            history.Add(new(ReadVariant(reader), reader.GetString(offset), reader.GetString(offset + 1),
                reader.GetString(offset + 2), reader.GetInt32(offset + 3), reader.GetDateTime(offset + 4),
                ReadText(reader, offset + 5)));
        return history.Count == 0 ? null : history;
    }

    /// <summary>Only the pending revision seen by the editor can acquire a decision.</summary>
    internal static async Task<bool> RecordDecisionAsync(NpgsqlTransaction transaction, Guid itineraryId,
        Guid editor, Guid proposalId, int revision, bool approve, string? rejectionReason, CancellationToken ct)
    {
        await using var update = transaction.Command($"""
            UPDATE fyi.economic_stop_proposal p
            SET status = @status, reviewed_by = @editor, reviewed_at = now(), rejection_reason = @reason
            WHERE p.id = @proposal AND p.itinerary_id = @id AND p.status = 'pending' AND p.revision = @revision
              AND (NOT @approve OR {RouteService.SegmentExists})
            """);
        update.Parameters.AddWithValue("id", itineraryId);
        update.Parameters.AddWithValue("proposal", proposalId);
        update.Parameters.AddWithValue("revision", revision);
        update.Parameters.AddWithValue("editor", editor);
        update.Parameters.AddWithValue("approve", approve);
        update.Parameters.AddWithValue("reason", NpgsqlDbType.Text, (object?)rejectionReason ?? DBNull.Value);
        update.Parameters.AddWithValue("status", approve ? "approved" : "rejected");
        return await update.ExecuteNonQueryAsync(ct) == 1;
    }
}
