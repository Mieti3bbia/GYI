using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Reads and writes proposals, history snapshots, and operator inboxes in PostgreSQL.</summary>
/// <param name="dataSource">The shared connection pool for the application database.</param>
public sealed class EconomicStopsService(NpgsqlDataSource dataSource) : IEconomicStopStore
{
    private readonly NotificationService notifications = new(dataSource);

    /// <inheritdoc />
    public Task<IReadOnlyList<OpenItinerary>> GetOpenItinerariesAsync(CancellationToken ct) =>
        ItineraryService.GetOpenItinerariesAsync(dataSource, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<Opportunity>> FindOpportunitiesAsync(ActivityArea area, CancellationToken ct) =>
        ItineraryService.FindOpportunitiesAsync(dataSource, area, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<EconomicStopProposal>> GetByOperatorAsync(Guid actor, CancellationToken ct) =>
        ProposalRows.GetByOperatorAsync(dataSource, actor, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<EconomicStopProposalHistoryEntry>?> GetHistoryAsync(
        Guid actor, Guid proposalId, CancellationToken ct) => AuditStore.GetHistoryAsync(dataSource, actor, proposalId, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<EconomicStopProposal>?> GetForEditorAsync(Guid editor, Guid id, CancellationToken ct) =>
        ProposalRows.GetForEditorAsync(dataSource, editor, id, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<EconomicStopVariant>> GetPublicVariantsAsync(Guid id, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await ExperienceService.ReadPublicVariantsAsync(connection, null, id, ct);
    }

    /// <inheritdoc />
    public Task<(ProposalWriteResult Result, Guid? Id)> SubmitAsync(Guid actor, EconomicStopInput input, CancellationToken ct) =>
        InsertProposalAsync(input.ItineraryId, service => service.SubmitAsync(actor, input, null, ct), ct);

    /// <inheritdoc />
    public Task<(ProposalWriteResult Result, Guid? Id)> CopyAsync(Guid actor, Guid proposalId, Guid itineraryId,
        Func<EconomicStopVariant, EconomicStopInput?> prepareCopy, CancellationToken ct) =>
        InsertProposalAsync(itineraryId, service => service.CopyAsync(actor, proposalId, prepareCopy, ct), ct);

    /// <inheritdoc />
    public Task<(ProposalWriteResult Result, Guid? Id)> ResubmitAsync(Guid actor, Guid proposalId,
        EconomicStopInput input, CancellationToken ct) =>
        InsertProposalAsync(input.ItineraryId, service => service.SubmitAsync(actor, input, proposalId, ct), ct);

    private Task<(ProposalWriteResult Result, Guid? Id)> InsertProposalAsync(Guid itineraryId,
        Func<ProposalService, Task<(ProposalWriteResult Result, Guid? Id)>> insert, CancellationToken ct) =>
        dataSource.WriteAsync(tx => insert(new ProposalService(tx, itineraryId)),
            outcome => outcome.Result == ProposalWriteResult.Saved, ct);

    /// <inheritdoc />
    public Task<bool> SetCancellationDeadlineAsync(Guid actor, Guid proposalId, int? hours, CancellationToken ct) =>
        dataSource.WriteAsync(tx => ProposalWrite.SetDeadlineAsync(tx, actor, proposalId, hours, ct), saved => saved, ct);

    /// <inheritdoc />
    public Task<ProposalWriteResult> ReviseAsync(Guid actor, Guid proposalId, int revision,
        EconomicStopInput input, CancellationToken ct) =>
        dataSource.WriteAsync(
            tx => new ProposalService(tx, input.ItineraryId).ReviseAsync(actor, proposalId, revision, input, ct),
            result => result == ProposalWriteResult.Saved, ct);

    /// <inheritdoc />
    public Task<ProposalWriteResult> WithdrawAsync(Guid actor, Guid proposalId, CancellationToken ct) =>
        ProposalService.WithdrawAsync(dataSource, actor, proposalId, ct);

    /// <inheritdoc />
    public Task<ProposalWriteResult> ReviewAsync(Guid editor, Guid id, Guid proposalId, int revision,
        bool approve, string? rejectionReason, CancellationToken ct) =>
        dataSource.WriteAsync(
            tx => new ProposalService(tx, id).ReviewAsync(editor, proposalId, revision, approve, rejectionReason, ct),
            result => result == ProposalWriteResult.Saved, ct);

    /// <inheritdoc />
    public Task<bool> RemoveAsync(Guid editor, Guid id, Guid proposalId, CancellationToken ct) =>
        ProposalService.RemoveAsync(dataSource, editor, id, proposalId, ct);

    /// <inheritdoc />
    public Task<OperatorInbox> GetInboxAsync(Guid actor, CancellationToken ct) =>
        notifications.GetInboxAsync(actor, ct);

    /// <inheritdoc />
    public Task SetActivityAreaAsync(Guid actor, ActivityArea? area, CancellationToken ct) =>
        notifications.SetActivityAreaAsync(actor, area, ct);

    /// <inheritdoc />
    public Task SetActivityCapAsync(Guid actor, int cap, bool active, CancellationToken ct) =>
        notifications.SetActivityCapAsync(actor, cap, active, ct);

    /// <inheritdoc />
    public Task<bool> ReadNotificationAsync(Guid actor, Guid id, CancellationToken ct) =>
        notifications.ReadNotificationAsync(actor, id, ct);

    /// <inheritdoc />
    public Task<bool> SetNotificationsEnabledAsync(Guid actor, bool enabled, CancellationToken ct) =>
        notifications.SetNotificationsEnabledAsync(actor, enabled, ct);
}
