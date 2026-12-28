using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>Owner and editor can see moderation data. Public queries require every member to be eligible.</summary>
internal static class PackageRows
{
    private const string Columns = """
        SELECT b.package_id, b.name, b.price,
               CASE WHEN b.archived_at IS NULL THEN b.status ELSE 'archived' END,
               b.revision, i.id, i.title, b.departure_stop_id,
               b.arrival_stop_id, b.departure_name, b.arrival_name,
               array_agg(p.id ORDER BY m.position), array_agg(m.name ORDER BY m.position),
               array_agg(m.price ORDER BY m.position),
        """;
    private const string Tables = """
        FROM fyi.experience_package b
        JOIN fyi.itinerary i ON i.id = b.itinerary_id
        JOIN fyi.users u ON u.id = b.operator_id
        JOIN fyi.experience_package_item m ON m.package_id = b.id
        JOIN fyi.economic_stop_proposal p ON p.id = m.proposal_id
        """;
    private const string Grouping = "GROUP BY b.id, i.id, u.id";
    private const string Ordering = "ORDER BY (b.status = 'pending') DESC, b.updated_at DESC, b.id";

    // Private workspaces show the most recent submission together with the live offer, if different.
    private const string Current = """
        b.deleted_at IS NULL AND b.archived_at IS NULL AND
        (b.status = 'approved' OR NOT EXISTS (
            SELECT 1 FROM fyi.experience_package newer
            WHERE newer.package_id = b.package_id AND newer.revision > b.revision))
        """;

    internal const string ForHistory = $"""
        {Columns} concat_ws(' ', u.firstname, u.lastname), b.rejection_reason, b.operator_id,
                  b.created_at, b.reviewed_by, b.reviewed_at, b.archived_at, b.deleted_at
        {Tables}
        WHERE b.operator_id = @actor AND b.package_id = @id
        {Grouping}
        ORDER BY b.revision DESC
        """;

    internal const string ForOperator = $"""
        {Columns} concat_ws(' ', u.firstname, u.lastname), b.rejection_reason
        {Tables}
        WHERE b.operator_id = @actor AND {Current}
        {Grouping}
        {Ordering}
        """;

    internal const string ForItinerary = $"""
        {Columns} CASE WHEN @editor IS NOT NULL THEN concat_ws(' ', u.firstname, u.lastname) END,
                  CASE WHEN @editor IS NOT NULL THEN b.rejection_reason END
        {Tables}
        WHERE i.id = @id AND {Current} AND (i.created_by = @editor OR
            (@editor IS NULL AND {CatalogService.Published} AND b.status = 'approved'))
        {Grouping}
        HAVING @editor IS NOT NULL OR (count(*) >= 2 AND b.price < sum(p.price) AND
               bool_and(p.itinerary_id = b.itinerary_id AND p.operator_id = b.operator_id
                    AND p.departure_stop_id = b.departure_stop_id AND p.arrival_stop_id = b.arrival_stop_id
                    AND {ExperienceService.Selectable}))
        {Ordering}
        """;

    internal static async Task<IReadOnlyList<ExperiencePackage>> ReadAsync(NpgsqlDataReader reader, CancellationToken ct)
    {
        var packages = new List<ExperiencePackage>();
        while (await reader.ReadAsync(ct)) packages.Add(ReadPackage(reader));
        return packages.GroupBy(item => item.Id).Select(group =>
        {
            var latest = group.MaxBy(item => item.Revision)!;
            var active = group.SingleOrDefault(item => item.Status == "approved" && item.Revision != latest.Revision);
            return active is null ? latest : latest with { ActiveVersion = active };
        }).ToArray();
    }

    internal static async Task<IReadOnlyList<PackageHistoryEntry>> ReadHistoryAsync(NpgsqlDataReader reader,
        CancellationToken ct)
    {
        var entries = new List<PackageHistoryEntry>();
        while (await reader.ReadAsync(ct))
        {
            var offer = ReadPackage(reader);
            var reviewedAt = ReadNullable<DateTime>(reader, 19);
            var outcome = reviewedAt is null ? offer.Status : offer.RejectionReason is null ? "approved" : "rejected";
            entries.Add(new(offer, reader.GetGuid(16), offer.OperatorName!, reader.GetDateTime(17), outcome,
                ReadNullable<Guid>(reader, 18), reviewedAt, ReadNullable<DateTime>(reader, 20),
                ReadNullable<DateTime>(reader, 21)));
        }
        return entries;
    }

    private static ExperiencePackage ReadPackage(NpgsqlDataReader reader)
    {
        var ids = reader.GetFieldValue<Guid[]>(11);
        var names = reader.GetFieldValue<string[]>(12);
        var prices = reader.GetFieldValue<decimal[]>(13);
        var items = ids.Select((id, index) => new PackageItem(id, names[index], prices[index])).ToArray();
        return new(reader.GetGuid(0), reader.GetString(1), reader.GetDecimal(2), reader.GetString(3),
            reader.GetInt32(4), reader.GetGuid(5), reader.GetString(6), reader.GetGuid(7), reader.GetGuid(8),
            reader.GetString(9), reader.GetString(10), items, ReadText(reader, 14), ReadText(reader, 15));
    }
}
