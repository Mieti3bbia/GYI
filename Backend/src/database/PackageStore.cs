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

        // Use the same lock order as proposal revision: itinerary, proposals, package.
        if (await write.LockMembersAsync(actor, route, input.ExperienceIds, ct) is not decimal total)
            return new(PackageOutcome.InvalidExperiences);
        if (input.Price is not decimal price || price <= 0 || price >= total || decimal.Round(price, 2) != price)
            return new(PackageOutcome.InvalidPrice, MaximumPrice: Math.Max(0, total - 0.01m));

        var saved = await write.SavePendingAsync(actor, id, input, price, ct);
        return saved.HasValue ? new(PackageOutcome.Saved, saved) : new(PackageOutcome.Changed);
    }

    public async Task<bool> DeleteAsync(Guid actor, Guid id, CancellationToken ct)
    {
        await using var delete = dataSource.CreateCommand(
            "DELETE FROM fyi.experience_package WHERE id = @id AND operator_id = @actor");
        delete.Parameters.AddWithValue("id", id);
        delete.Parameters.AddWithValue("actor", actor);
        return await delete.ExecuteNonQueryAsync(ct) == 1;
    }

    public Task<PackageOutcome> ReviewAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct) =>
        dataSource.WriteAsync(async tx =>
        {
            var participation = await ItineraryService.LockParticipationAsync(tx, itineraryId, editor, ct);
            if (participation == Participation.NotFound) return PackageOutcome.NotFound;
            if (approve && participation == Participation.Closed) return PackageOutcome.Closed;

            var decided = await new PackageWrite(tx).DecideAsync(editor, itineraryId, id, revision, approve, reason, ct);
            return decided ? PackageOutcome.Saved : PackageOutcome.Changed;
        }, result => result == PackageOutcome.Saved, ct);
}
