using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>Owner and editor can see moderation data. Public queries require every member to be eligible.</summary>
internal static class PackageRows
{
    private const string Columns = """
        SELECT b.id, b.name, b.price, b.status, b.revision, i.id, i.title, b.departure_stop_id,
               b.arrival_stop_id, b.departure_name, b.arrival_name,
               array_agg(p.id ORDER BY m.position), array_agg(p.name ORDER BY m.position),
               array_agg(p.price ORDER BY m.position),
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

    internal const string ForOperator = $"""
        {Columns} concat_ws(' ', u.firstname, u.lastname), b.rejection_reason
        {Tables}
        WHERE b.operator_id = @actor
        {Grouping}
        {Ordering}
        """;

    internal const string ForItinerary = $"""
        {Columns} CASE WHEN @editor IS NOT NULL THEN concat_ws(' ', u.firstname, u.lastname) END,
                  CASE WHEN @editor IS NOT NULL THEN b.rejection_reason END
        {Tables}
        WHERE i.id = @id AND (i.created_by = @editor OR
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
        while (await reader.ReadAsync(ct))
        {
            var ids = reader.GetFieldValue<Guid[]>(11);
            var names = reader.GetFieldValue<string[]>(12);
            var prices = reader.GetFieldValue<decimal[]>(13);
            var items = ids.Select((id, index) => new PackageItem(id, names[index], prices[index])).ToArray();
            packages.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetDecimal(2), reader.GetString(3),
                reader.GetInt32(4), reader.GetGuid(5), reader.GetString(6), reader.GetGuid(7), reader.GetGuid(8),
                reader.GetString(9), reader.GetString(10), items, ReadText(reader, 14), ReadText(reader, 15)));
        }
        return packages;
    }
}
