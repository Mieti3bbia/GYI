using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Shared Npgsql operations for queries and transaction-scoped writes.</summary>
internal static class Postgres
{
    // Commands in a workflow must run on the connection that owns the transaction and its locks.
    internal static NpgsqlCommand Command(this NpgsqlTransaction transaction, string sql) =>
        new(sql, transaction.Connection, transaction);

    internal static string? ReadText(NpgsqlDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);

    internal static T? ReadNullable<T>(NpgsqlDataReader reader, int column) where T : struct =>
        reader.IsDBNull(column) ? null : reader.GetFieldValue<T>(column);

    // Both proposal eligibility and route changes use directed adjacency, not just endpoint membership.
    internal const string SegmentExists = """
        EXISTS (SELECT 1 FROM fyi.itinerary_segments s WHERE s.itinerary_id = p.itinerary_id
                AND s.departure_stop_id = p.departure_stop_id AND s.arrival_stop_id = p.arrival_stop_id)
        """;
}
