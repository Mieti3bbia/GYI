using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>
/// Locks the itinerary before the proposal on every multi-step write. Eligibility checks and
/// changes therefore observe the same publication, participation setting and directed segments.
/// </summary>
internal sealed class ProposalService(NpgsqlTransaction transaction, Guid itineraryId)
{
    private readonly ProposalWrite write = new(transaction, itineraryId);

    internal async Task<(ProposalWriteResult Result, Guid? Id)> CopyAsync(Guid actor, Guid proposalId,
        Func<EconomicStopVariant, EconomicStopInput?> prepareCopy, CancellationToken ct)
    {
        var participation = await ItineraryService.LockParticipationAsync(transaction, itineraryId, editor: null, ct);
        if (participation == Participation.NotFound) return (ProposalWriteResult.NotFound, null);
        var source = await write.ReadCopySourceAsync(actor, proposalId, ct);
        if (source is null) return (ProposalWriteResult.NotFound, null);
        if (participation == Participation.Closed) return (ProposalWriteResult.Closed, null);
        var input = prepareCopy(source.Stop);
        if (input is null || input.ItineraryId != itineraryId) return (ProposalWriteResult.InvalidInput, null);
        if (source.ItineraryId == itineraryId && source.Stop.DepartureStopId == input.DepartureStopId &&
            source.Stop.ArrivalStopId == input.ArrivalStopId)
            return (ProposalWriteResult.SameSegment, null);

        return InsertResult(await write.InsertAsync(actor, input, ct, copiedFrom: proposalId));
    }

    internal async Task<(ProposalWriteResult Result, Guid? Id)> SubmitAsync(Guid actor,
        EconomicStopInput input, Guid? sourceId, CancellationToken ct)
    {
        var participation = await ItineraryService.LockParticipationAsync(transaction, itineraryId, editor: null, ct);
        if (participation == Participation.NotFound) return (ProposalWriteResult.NotFound, null);

        // Missing and ineligible sources have their own responses even when participation is closed.
        var source = sourceId.HasValue ? await write.ReadSourceAsync(actor, sourceId.Value, ct) : null;
        if (sourceId.HasValue && source is null) return (ProposalWriteResult.NotFound, null);
        if (source is { Rejected: false }) return (ProposalWriteResult.NotRejected, null);
        if (participation == Participation.Closed) return (ProposalWriteResult.Closed, null);
        if (source is { HasNonRejectedChild: true }) return (ProposalWriteResult.AlreadyResubmitted, null);

        return InsertResult(await write.InsertAsync(actor, input, ct, resubmittedFrom: sourceId));
    }

    // The guarded INSERT returns an ID only when the segment still exists in the requested direction.
    private static (ProposalWriteResult Result, Guid? Id) InsertResult(Guid? id) =>
        id is null ? (ProposalWriteResult.InvalidSegment, null) : (ProposalWriteResult.Saved, id);

    internal async Task<ProposalWriteResult> ReviseAsync(Guid actor, Guid proposalId, int revision,
        EconomicStopInput input, CancellationToken ct)
    {
        // Participation controls new submissions. An existing proposal can still be revised.
        var participation = await ItineraryService.LockParticipationAsync(transaction, itineraryId, editor: null, ct);
        if (participation == Participation.NotFound)
            return ProposalWriteResult.NotFound;

        var current = await write.LockRevisionAsync(actor, proposalId, ct);
        if (current is null) return ProposalWriteResult.NotFound;
        var (stop, status, version) = current.Value;
        if (status is not ("pending" or "approved") || version != revision) return ProposalWriteResult.Changed;

        var change = input.ForRevisionOf(stop);
        if (!change.MatchesReviewedContent(stop))
            return await write.ReplaceContentAsync(proposalId, change, ct)
                ? ProposalWriteResult.Saved : ProposalWriteResult.InvalidSegment;

        // A deadline edit must preserve the decision, content version and eligibility of existing packages.
        if (change.CancellationDeadlineHours == stop.CancellationDeadlineHours) return ProposalWriteResult.Unchanged;
        return await ProposalWrite.SetDeadlineAsync(transaction, actor, proposalId, change.CancellationDeadlineHours, ct)
            ? ProposalWriteResult.Saved : ProposalWriteResult.NotFound;
    }

    internal async Task<ProposalWriteResult> ReviewAsync(Guid editor, Guid proposalId, int revision,
        bool approve, string? rejectionReason, CancellationToken ct)
    {
        var participation = await ItineraryService.LockParticipationAsync(transaction, itineraryId, editor, ct);
        if (participation == Participation.NotFound) return ProposalWriteResult.NotFound;
        if (approve && participation == Participation.Closed) return ProposalWriteResult.Closed;

        var recorded = await AuditStore.RecordDecisionAsync(transaction, itineraryId, editor,
            proposalId, revision, approve, rejectionReason, ct);
        if (!recorded) return ProposalWriteResult.Changed;

        // A delivery failure rolls back both the decision and the archived state.
        await ReviewNotifications.ProposalAsync(transaction, proposalId, ct);
        return ProposalWriteResult.Saved;
    }

    // Owner withdrawal and editor removal each require a single guarded update. The history
    // trigger runs in the same statement and ignores repeated requests with unchanged state.
    internal static async Task<ProposalWriteResult> WithdrawAsync(NpgsqlDataSource dataSource, Guid actor,
        Guid proposalId, CancellationToken ct)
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

    internal static async Task<bool> RemoveAsync(NpgsqlDataSource dataSource, Guid editor, Guid id,
        Guid proposalId, CancellationToken ct)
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
