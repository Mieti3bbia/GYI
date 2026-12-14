using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.Postgres;
using static FYI.Managers.Database.ProposalRows;

namespace FYI.Managers.Database;

/// <summary>Reads and writes proposals, history snapshots, and operator inboxes in PostgreSQL.</summary>
/// <param name="dataSource">The shared connection pool for the application database.</param>
public sealed partial class EconomicStopsService(NpgsqlDataSource dataSource) : IEconomicStopStore
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<EconomicStopProposal>> GetByOperatorAsync(Guid actor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ProposalColumns} FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            JOIN fyi.users submitter ON submitter.id = p.operator_id
            WHERE p.operator_id = @actor ORDER BY p.updated_at DESC, p.id
            """);
        command.Parameters.AddWithValue("actor", actor);
        return await ReadProposalsAsync(command, ct) ?? [];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EconomicStopProposalHistoryEntry>?> GetHistoryAsync(
        Guid actor, Guid proposalId, CancellationToken ct)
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
        while (await reader.ReadAsync(ct))
            history.Add(new(ReadVariant(reader), reader.GetString(8), reader.GetString(9), reader.GetString(10),
                reader.GetInt32(11), reader.GetDateTime(12), ReadText(reader, 13)));
        return history.Count == 0 ? null : history;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EconomicStopProposal>?> GetForEditorAsync(Guid editor, Guid id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ProposalColumns} FROM fyi.itinerary i
            LEFT JOIN fyi.economic_stop_proposal p ON p.itinerary_id = i.id
            LEFT JOIN fyi.users submitter ON submitter.id = p.operator_id
            WHERE i.id = @id AND i.created_by = @editor
            ORDER BY (p.status = 'pending') DESC, p.created_at DESC, p.id
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        return await ReadProposalsAsync(command, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EconomicStopVariant>> GetPublicVariantsAsync(Guid id, CancellationToken ct)
    {
        // Closing participation affects submissions and approvals. Existing variants follow the published segment.
        await using var command = dataSource.CreateCommand($"""
            SELECT {VariantColumns} FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            WHERE i.id = @id AND i.status = 'confirmed' AND p.status = 'approved' AND {SegmentExists}
            ORDER BY p.created_at, p.id
            """);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var variants = new List<EconomicStopVariant>();
        while (await reader.ReadAsync(ct)) variants.Add(ReadVariant(reader));
        return variants;
    }

    /// <inheritdoc />
    public Task<(ProposalWriteResult Result, Guid? Id)> SubmitAsync(Guid actor, EconomicStopInput input, CancellationToken ct) =>
        InsertProposalAsync(actor, input, null, ct);

    /// <inheritdoc />
    public Task<(ProposalWriteResult Result, Guid? Id)> ResubmitAsync(Guid actor, Guid proposalId,
        EconomicStopInput input, CancellationToken ct) => InsertProposalAsync(actor, input, proposalId, ct);

    private async Task<(ProposalWriteResult Result, Guid? Id)> InsertProposalAsync(Guid actor, EconomicStopInput input,
        Guid? sourceId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var write = new ProposalWrite(transaction, input.ItineraryId);
        var open = await write.LockParticipationAsync(editor: null, ct);
        if (open is null) return (ProposalWriteResult.NotFound, null);

        // Missing and ineligible sources have their own responses even when participation is closed.
        var source = sourceId.HasValue ? await write.ReadSourceAsync(actor, sourceId.Value, ct) : null;
        if (sourceId.HasValue && source is null) return (ProposalWriteResult.NotFound, null);
        if (source is { Rejected: false }) return (ProposalWriteResult.NotRejected, null);
        if (!open.Value) return (ProposalWriteResult.Closed, null);
        if (source is { HasNonRejectedChild: true }) return (ProposalWriteResult.AlreadyResubmitted, null);

        var id = await write.InsertAsync(actor, input, sourceId, ct);
        if (id is null) return (ProposalWriteResult.InvalidSegment, null);
        await transaction.CommitAsync(ct);
        return (ProposalWriteResult.Saved, id);
    }

    /// <inheritdoc />
    public async Task<ProposalWriteResult> ReviseAsync(Guid actor, Guid proposalId, int revision,
        EconomicStopInput input, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var write = new ProposalWrite(transaction, input.ItineraryId);
        // Closing participation prevents new submissions, but an existing proposal can still be revised.
        if (await write.LockParticipationAsync(editor: null, ct) is null)
            return ProposalWriteResult.NotFound;

        var result = await write.ReviseAsync(actor, proposalId, revision, input, ct);
        if (result == ProposalWriteResult.Saved) await transaction.CommitAsync(ct);
        return result;
    }

    /// <inheritdoc />
    public async Task<ProposalWriteResult> WithdrawAsync(Guid actor, Guid proposalId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            WITH withdrawn AS (
                UPDATE fyi.economic_stop_proposal SET status = 'withdrawn'
                WHERE id = @proposal AND operator_id = @actor AND status <> 'removed'
                RETURNING id
            )
            SELECT EXISTS (SELECT 1 FROM withdrawn)
            FROM fyi.economic_stop_proposal WHERE id = @proposal AND operator_id = @actor
            """);
        command.Parameters.AddWithValue("proposal", proposalId);
        command.Parameters.AddWithValue("actor", actor);
        return await command.ExecuteScalarAsync(ct) switch
        {
            true => ProposalWriteResult.Saved,
            false => ProposalWriteResult.Changed,
            _ => ProposalWriteResult.NotFound
        };
    }

    /// <inheritdoc />
    public async Task<ProposalWriteResult> ReviewAsync(Guid editor, Guid id, Guid proposalId, int revision,
        bool approve, string? rejectionReason, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var write = new ProposalWrite(transaction, id);
        var open = await write.LockParticipationAsync(editor, ct);
        if (open is null) return ProposalWriteResult.NotFound;
        if (approve && !open.Value) return ProposalWriteResult.Closed;

        var result = await write.ReviewAsync(editor, proposalId, revision, approve, rejectionReason, ct);
        if (result == ProposalWriteResult.Saved) await transaction.CommitAsync(ct);
        return result;
    }

    /// <inheritdoc />
    public async Task<bool> RemoveAsync(Guid editor, Guid id, Guid proposalId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE fyi.economic_stop_proposal p SET status = 'removed'
            FROM fyi.itinerary i
            WHERE i.id = @id AND i.created_by = @editor
              AND p.itinerary_id = i.id AND p.id = @proposal AND p.status IN ('approved', 'removed')
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("proposal", proposalId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
