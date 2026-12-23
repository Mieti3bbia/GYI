using System.Data;
using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Validates the complete selection on creation and rechecks availability at every visit.</summary>
public sealed class SharedRouteStore(NpgsqlDataSource dataSource) : ISharedRouteStore
{
    /// <inheritdoc />
    public async Task<RouteReference?> CreateAsync(Guid itineraryId, Guid[] experienceIds, CancellationToken ct)
    {
        // The same statement validates ownership, publication and directed segments before saving.
        // An empty selection is valid. A single invalid ID rejects the entire request.
        await using var command = dataSource.CreateCommand($"""
            WITH expired AS (
                DELETE FROM fyi.shared_route WHERE expires_at <= now()
            ), eligible AS (
                SELECT requested.position, p.name
                FROM unnest(@ids::uuid[]) WITH ORDINALITY AS requested(id, position)
                JOIN fyi.economic_stop_proposal p ON p.id = requested.id
                WHERE p.itinerary_id = @route AND {ExperienceService.Selectable}
            )
            INSERT INTO fyi.shared_route (itinerary_id, experience_ids, experience_names)
            SELECT i.id, @ids, ARRAY(SELECT name FROM eligible ORDER BY position)
            FROM fyi.itinerary i
            WHERE i.id = @route AND {CatalogService.Published}
              AND (SELECT count(*) FROM eligible) = cardinality(@ids)
            RETURNING reference, expires_at
            """);
        command.Parameters.AddWithValue("route", itineraryId);
        command.Parameters.AddWithValue("ids", experienceIds);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new(reader.GetGuid(0), reader.GetDateTime(1)) : null;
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
            SELECT s.itinerary_id, i.status, s.experience_ids, s.experience_names, s.expires_at
            FROM fyi.shared_route s JOIN fyi.itinerary i ON i.id = s.itinerary_id
            WHERE s.reference = @reference AND s.expires_at > now()
            """);
        command.Parameters.AddWithValue("reference", reference);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new(reader.GetGuid(0), reader.GetString(1), reader.GetFieldValue<Guid[]>(2),
                reader.GetFieldValue<string[]>(3), reader.GetDateTime(4))
            : null;
    }
}
