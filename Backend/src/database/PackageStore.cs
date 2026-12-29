using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Owns package queries and commits only successful writes, including the corresponding notification.</summary>
public sealed class PackageStore(NpgsqlDataSource dataSource) : IPackageStore
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<ExperiencePackage>> MineAsync(Guid actor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(PackageRows.ForOperator);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await PackageRows.ReadAsync(reader, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PackageHistoryEntry>> HistoryAsync(Guid actor, Guid id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(PackageRows.ForHistory);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await PackageRows.ReadHistoryAsync(reader, ct);
    }

    /// <inheritdoc />
    public Task<PackageResult> SaveAsync(Guid actor, Guid? id, PackageInput input, CancellationToken ct) =>
        dataSource.WriteAsync(tx => new PackageService(tx).SaveAsync(actor, id, input, ct),
            result => result.Outcome == PackageOutcome.Saved, ct);

    /// <inheritdoc />
    public Task<bool> DeleteAsync(Guid actor, Guid id, CancellationToken ct) =>
        dataSource.WriteAsync(tx => new PackageService(tx).DeleteAsync(actor, id, ct),
            deleted => deleted, ct);

    /// <inheritdoc />
    public Task<PackageOutcome> ReviewAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct) =>
        dataSource.WriteAsync(tx => new PackageService(tx).ReviewAsync(editor, itineraryId, id, revision, approve, reason, ct),
            result => result == PackageOutcome.Saved, ct);
}
