using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Package eligibility is evaluated on locked proposals, before any write.</summary>
public sealed class PackageStore(NpgsqlDataSource dataSource) : IPackageStore
{
    public async Task<IReadOnlyList<ExperiencePackage>> MineAsync(Guid actor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(PackageRows.ForOperator);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await PackageRows.ReadAsync(reader, ct);
    }

    public async Task<IReadOnlyList<PackageHistoryEntry>> HistoryAsync(Guid actor, Guid id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(PackageRows.ForHistory);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await PackageRows.ReadHistoryAsync(reader, ct);
    }

    public Task<PackageResult> SaveAsync(Guid actor, Guid? id, PackageInput input, CancellationToken ct) =>
        dataSource.WriteAsync(tx => SaveAsync(tx, actor, id, input, ct),
            result => result.Outcome == PackageOutcome.Saved, ct);

    private static async Task<PackageResult> SaveAsync(NpgsqlTransaction tx, Guid actor, Guid? id,
        PackageInput input, CancellationToken ct)
    {
        if (input.ExperienceIds.Length < 2 || input.ExperienceIds.Distinct().Count() != input.ExperienceIds.Length)
            return new(PackageOutcome.InvalidExperiences);

        var write = new PackageWrite(tx);
        if (await write.FindRouteAsync(actor, id, input.ExperienceIds[0], ct) is not Guid route)
            return new(id.HasValue ? PackageOutcome.NotFound : PackageOutcome.InvalidExperiences);

        var participation = await ItineraryService.LockParticipationAsync(tx, route, null, ct);
        if (participation == Participation.NotFound) return new(PackageOutcome.NotFound);
        // As with single experiences, closing participation stops new submissions, not corrections.
        if (!id.HasValue && participation == Participation.Closed) return new(PackageOutcome.Closed);

        var revision = 1;
        if (id.HasValue)
        {
            var next = await write.NextRevisionAsync(actor, id.Value, input.Revision, ct);
            if (next.Outcome != PackageOutcome.Saved) return new(next.Outcome);
            revision = next.Revision;
        }

        // Use the same lock order as proposal revision: itinerary, proposals, package.
        if (await write.LockMembersAsync(actor, route, input.ExperienceIds, ct) is not decimal total)
            return new(PackageOutcome.InvalidExperiences);
        if (input.Price is not decimal price || price <= 0 || price >= total || decimal.Round(price, 2) != price)
            return new(PackageOutcome.InvalidPrice, MaximumPrice: Math.Max(0, total - 0.01m));

        var saved = await write.SavePendingAsync(actor, id, revision, input, price, ct);
        return new(PackageOutcome.Saved, saved);
    }

    public Task<bool> DeleteAsync(Guid actor, Guid id, CancellationToken ct) =>
        dataSource.WriteAsync(async tx =>
        {
            var write = new PackageWrite(tx);
            if (await write.FindRouteAsync(actor, id, Guid.Empty, ct) is not Guid route) return false;
            if (await ItineraryService.LockParticipationAsync(tx, route, null, ct) == Participation.NotFound)
                return false;
            return await write.DeleteAsync(actor, id, ct);
        }, deleted => deleted, ct);

    public Task<PackageOutcome> ReviewAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct) =>
        dataSource.WriteAsync(async tx =>
        {
            var participation = await ItineraryService.LockParticipationAsync(tx, itineraryId, editor, ct);
            if (participation == Participation.NotFound) return PackageOutcome.NotFound;
            if (approve && participation == Participation.Closed) return PackageOutcome.Closed;

            var decided = await new PackageWrite(tx).DecideAsync(editor, itineraryId, id, revision, approve, reason, ct);
            if (!decided) return PackageOutcome.Changed;
            if (revision > 1) await NotificationService.NotifyPackageDecisionAsync(tx, id, revision, ct);
            return PackageOutcome.Saved;
        }, result => result == PackageOutcome.Saved, ct);
}
