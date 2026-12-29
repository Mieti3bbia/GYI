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
               array_agg(m.price ORDER BY m.position), array_agg(p.cancellation_deadline_hours ORDER BY m.position),
               array_agg(ratings.average_score ORDER BY m.position), array_agg(ratings.rating_count ORDER BY m.position),
        """;
    // All projections share the offer, six ordered member arrays and two moderation fields.
    // The history query appends the author and timestamps after that common prefix.
    private const int Members = 11;
    private const int Moderation = Members + 6;
    private const int History = Moderation + 2;

    private const string Tables = $"""
        FROM fyi.experience_package b
        JOIN fyi.itinerary i ON i.id = b.itinerary_id
        JOIN fyi.users u ON u.id = b.operator_id
        JOIN fyi.experience_package_item m ON m.package_id = b.id
        JOIN fyi.economic_stop_proposal p ON p.id = m.proposal_id
        {ProposalRows.RatingSummary}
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
        return packages.GroupBy(item => item.Id).Select(ExperiencePackage.Latest).ToArray();
    }

    internal static async Task<IReadOnlyList<PackageHistoryEntry>> ReadHistoryAsync(NpgsqlDataReader reader,
        CancellationToken ct)
    {
        var entries = new List<PackageHistoryEntry>();
        while (await reader.ReadAsync(ct))
        {
            var offer = ReadPackage(reader);
            var reviewedAt = ReadNullable<DateTime>(reader, History + 3);
            var outcome = offer.ReviewOutcome(reviewedAt);
            entries.Add(new(offer, reader.GetGuid(History), offer.OperatorName!, reader.GetDateTime(History + 1),
                outcome, ReadNullable<Guid>(reader, History + 2), reviewedAt,
                ReadNullable<DateTime>(reader, History + 4), ReadNullable<DateTime>(reader, History + 5)));
        }
        return entries;
    }

    private static ExperiencePackage ReadPackage(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetString(1), reader.GetDecimal(2), reader.GetString(3),
            reader.GetInt32(4), reader.GetGuid(5), reader.GetString(6), reader.GetGuid(7), reader.GetGuid(8),
            reader.GetString(9), reader.GetString(10), ReadMembers(reader),
            ReadText(reader, Moderation), ReadText(reader, Moderation + 1));

    private static PackageItem[] ReadMembers(NpgsqlDataReader reader)
    {
        var ids = reader.GetFieldValue<Guid[]>(Members);
        var names = reader.GetFieldValue<string[]>(Members + 1);
        var prices = reader.GetFieldValue<decimal[]>(Members + 2);
        // Deadlines and ratings belong to the experience and can change independently of the offer.
        var deadlines = reader.GetFieldValue<int?[]>(Members + 3);
        var averages = reader.GetFieldValue<decimal?[]>(Members + 4);
        var counts = reader.GetFieldValue<int[]>(Members + 5);
        return ids.Select((id, index) => new PackageItem(id, names[index], prices[index], deadlines[index],
            averages[index], counts[index])).ToArray();
    }
}
