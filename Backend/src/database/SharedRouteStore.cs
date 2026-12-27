using System.Data;
using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Validates the complete selection on creation and rechecks availability at every visit.</summary>
public sealed class SharedRouteStore(NpgsqlDataSource dataSource) : ISharedRouteStore
{
    /// <inheritdoc />
    public Task<VisitSelection?> PreviewAsync(Guid itineraryId, Guid[] experienceIds, Guid[] packageIds,
        CancellationToken ct) =>
        InSnapshotAsync(tx => ShareService.PreviewAsync(tx, itineraryId, experienceIds, packageIds, ct), ct);

    /// <inheritdoc />
    public Task<RouteReference?> CreateAsync(Guid itineraryId, Guid[] experienceIds, Guid[] packageIds,
        CancellationToken ct) =>
        InSnapshotAsync<RouteReference?>(async tx =>
        {
            var selection = await ShareService.PreviewAsync(tx, itineraryId, experienceIds, packageIds, ct);
            if (selection is null) return null;
            return await SharedRouteRows.InsertAsync(tx, itineraryId, experienceIds, packageIds, selection, ct);
        }, ct, commit: link => link is not null);

    /// <inheritdoc />
    public async Task<(SharedRouteStatus Status, SharedRoute? Route)> ResolveAsync(Guid reference, CancellationToken ct)
    {
        var result = await InSnapshotAsync<(SharedRouteStatus, SharedRoute?)?>(async tx =>
        {
            var selection = await SharedRouteRows.ReadSelectionAsync(tx, reference, ct);
            if (selection is null) return null;
            return await ShareService.ResolveAsync(tx, selection, ct);
        }, ct, commit: resolved => resolved.HasValue);
        return result ?? (SharedRouteStatus.Invalid, null);
    }

    // Publication, variants and package contents must be read from one catalog snapshot.
    private Task<T> InSnapshotAsync<T>(Func<NpgsqlTransaction, Task<T>> action, CancellationToken ct,
        Func<T, bool>? commit = null) =>
        dataSource.InTransactionAsync(IsolationLevel.RepeatableRead, action, commit, ct);
}
