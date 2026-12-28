using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Persists names in the same order as the IDs so unavailable choices can be identified later.</summary>
internal static class SharedRouteRows
{
    internal static async Task<RouteReference> InsertAsync(NpgsqlTransaction tx, Guid itineraryId,
        VisitSelection selection, int[] revisions, CancellationToken ct)
    {
        await using var command = tx.Command("""
            WITH expired AS (
                DELETE FROM fyi.shared_route WHERE expires_at <= now()
            )
            INSERT INTO fyi.shared_route (itinerary_id, experience_ids, experience_names, package_ids, package_names, package_revisions)
            VALUES (@route, @ids, @names, @packages, @packageNames, @revisions)
            RETURNING reference, expires_at
            """);
        command.Parameters.AddWithValue("route", itineraryId);
        command.Parameters.AddWithValue("ids", selection.Experiences.Select(item => item.Id).ToArray());
        command.Parameters.AddWithValue("names", selection.Experiences.Select(item => item.Name).ToArray());
        command.Parameters.AddWithValue("packages", selection.Packages.Select(item => item.Id).ToArray());
        command.Parameters.AddWithValue("revisions", revisions);
        command.Parameters.AddWithValue("packageNames", selection.Packages.Select(item => item.Name).ToArray());
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return new(reader.GetGuid(0), reader.GetDateTime(1));
    }

    internal static async Task<SavedSelection?> ReadSelectionAsync(NpgsqlTransaction transaction, Guid reference,
        CancellationToken ct)
    {
        await using var command = transaction.Command("""
            SELECT s.itinerary_id, i.status, s.experience_ids, s.experience_names, s.package_ids, s.package_names,
                   s.package_revisions, s.expires_at
            FROM fyi.shared_route s JOIN fyi.itinerary i ON i.id = s.itinerary_id
            WHERE s.reference = @reference AND s.expires_at > now()
            """);
        command.Parameters.AddWithValue("reference", reference);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var request = new VisitRequest(reader.GetFieldValue<Guid[]>(2), reader.GetFieldValue<Guid[]>(4),
            reader.GetFieldValue<int[]>(6));
        return new(reader.GetGuid(0), reader.GetString(1), request, reader.GetFieldValue<string[]>(3),
            reader.GetFieldValue<string[]>(5), reader.GetDateTime(7));
    }

    // A supplied revision is a comparison point, never a request to buy or select an old offer.
    // Pending, rejected and superseded initial submissions must never disclose a private price.
    internal static async Task<Dictionary<Guid, PackageBaseline>> ReadBaselinesAsync(NpgsqlTransaction tx,
        Guid route, Guid[] ids, int[]? versions, CancellationToken ct)
    {
        var result = new Dictionary<Guid, PackageBaseline>();
        if (versions is null || versions.Length == 0) return result;
        await using var command = tx.Command("""
            SELECT b.package_id, b.revision, b.price, array_agg(m.proposal_id)
            FROM unnest(@ids::uuid[], @versions::integer[]) selected(id, revision)
            JOIN fyi.experience_package b ON b.package_id = selected.id AND b.revision = selected.revision
            JOIN fyi.experience_package_item m ON b.id = m.package_id
            WHERE b.itinerary_id = @route AND b.reviewed_at IS NOT NULL AND b.rejection_reason IS NULL
              AND b.status IN ('approved', 'unavailable') AND b.deleted_at IS NULL
            GROUP BY b.id
            """);
        command.Parameters.AddWithValue("ids", ids);
        command.Parameters.AddWithValue("versions", versions);
        command.Parameters.AddWithValue("route", route);
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            result.Add(reader.GetGuid(0), new(reader.GetInt32(1), reader.GetDecimal(2), reader.GetFieldValue<Guid[]>(3)));
        return result;
    }
}
