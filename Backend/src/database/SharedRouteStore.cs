using System.Data;
using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Validates the complete selection on creation and rechecks availability at every visit.</summary>
public sealed class SharedRouteStore(NpgsqlDataSource dataSource) : ISharedRouteStore
{
    /// <inheritdoc />
    public async Task<VisitSelection?> PreviewAsync(Guid itineraryId, Guid[] experienceIds, Guid[] packageIds,
        CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var selection = await ShareService.PreviewAsync(tx, itineraryId, experienceIds, packageIds, ct);
        await tx.CommitAsync(ct);
        return selection;
    }

    /// <inheritdoc />
    public async Task<RouteReference?> CreateAsync(Guid itineraryId, Guid[] experienceIds, Guid[] packageIds,
        CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var selection = await ShareService.PreviewAsync(tx, itineraryId, experienceIds, packageIds, ct);
        if (selection is null) return null;

        await using var command = tx.Command("""
            WITH expired AS (
                DELETE FROM fyi.shared_route WHERE expires_at <= now()
            )
            INSERT INTO fyi.shared_route (itinerary_id, experience_ids, experience_names, package_ids, package_names)
            VALUES (@route, @ids, @names, @packages, @packageNames)
            RETURNING reference, expires_at
            """);
        command.Parameters.AddWithValue("route", itineraryId);
        command.Parameters.AddWithValue("ids", experienceIds);
        command.Parameters.AddWithValue("names", selection.Experiences.Select(item => item.Name).ToArray());
        command.Parameters.AddWithValue("packages", packageIds);
        command.Parameters.AddWithValue("packageNames", selection.Packages.Select(item => item.Name).ToArray());
        RouteReference link;
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            link = new(reader.GetGuid(0), reader.GetDateTime(1));
        }
        await tx.CommitAsync(ct);
        return link;
    }

    /// <inheritdoc />
    public async Task<(SharedRouteStatus Status, SharedRoute? Route)> ResolveAsync(Guid reference, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        // A concurrent review or publication change cannot mix versions between these three reads.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var selection = await ReadSelectionAsync(transaction, reference, ct);
        if (selection is null) return (SharedRouteStatus.Invalid, null);

        var result = await ShareService.ResolveAsync(transaction, selection, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private static async Task<SavedSelection?> ReadSelectionAsync(NpgsqlTransaction transaction, Guid reference,
        CancellationToken ct)
    {
        await using var command = transaction.Command("""
            SELECT s.itinerary_id, i.status, s.experience_ids, s.experience_names, s.package_ids, s.package_names, s.expires_at
            FROM fyi.shared_route s JOIN fyi.itinerary i ON i.id = s.itinerary_id
            WHERE s.reference = @reference AND s.expires_at > now()
            """);
        command.Parameters.AddWithValue("reference", reference);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new(reader.GetGuid(0), reader.GetString(1), reader.GetFieldValue<Guid[]>(2),
                reader.GetFieldValue<string[]>(3), reader.GetFieldValue<Guid[]>(4), reader.GetFieldValue<string[]>(5),
                reader.GetDateTime(6))
            : null;
    }
}
