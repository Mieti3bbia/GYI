using GYI.src.dataModels;
using Npgsql;
using System.Text.Json;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>
/// Every query that returns proposal content starts with the same variant columns.
/// These fields form the public record. Moderation data follows only in owner and editor queries.
/// </summary>
internal static class ProposalRows
{
    internal const string VariantColumns = """
        p.id, p.departure_stop_id, p.arrival_stop_id, p.name, p.description, p.latitude, p.longitude, p.price,
        p.availability, p.duration_minutes
        """;
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string ProposalColumns = VariantColumns + """
        , p.itinerary_id, i.title, p.departure_name, p.arrival_name, p.status,
          concat_ws(' ', submitter.firstname, submitter.lastname), p.rejection_reason, p.revision, p.updated_at,
          p.resubmitted_from_id, p.copied_from_id, CASE WHEN p.copied_from_id IS NOT NULL THEN p.created_at END
        """;

    internal static EconomicStopVariant ReadVariant(NpgsqlDataReader reader) => new(
        reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3), reader.GetString(4),
        reader.GetDecimal(5), reader.GetDecimal(6), reader.GetDecimal(7),
        reader.IsDBNull(8) ? null : JsonSerializer.Deserialize<EconomicStopTimeRange[]>(reader.GetString(8), JsonOptions)
            ?? throw new JsonException("Invalid proposal availability."),
        reader.IsDBNull(9) ? null : reader.GetInt32(9));

    internal static async Task<IReadOnlyList<EconomicStopProposal>> GetByOperatorAsync(NpgsqlDataSource dataSource,
        Guid actor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ProposalColumns} FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            JOIN fyi.users submitter ON submitter.id = p.operator_id
            WHERE p.operator_id = @actor ORDER BY p.updated_at DESC, p.id
            """);
        command.Parameters.AddWithValue("actor", actor);
        return await ReadProposalsAsync(command, ct) ?? [];
    }

    internal static async Task<IReadOnlyList<EconomicStopProposal>?> GetForEditorAsync(NpgsqlDataSource dataSource,
        Guid editor, Guid id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ProposalColumns} FROM fyi.itinerary i
            LEFT JOIN fyi.economic_stop_proposal p ON p.itinerary_id = i.id
            LEFT JOIN fyi.users submitter ON submitter.id = p.operator_id
            WHERE i.id = @id AND i.created_by = @editor
            ORDER BY (p.status = 'pending') DESC, p.created_at DESC, p.id
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        return await ReadProposalsAsync(command, ct);
    }

    /// <summary>Distinguishes an absent itinerary row from the empty proposal list of an owned itinerary.</summary>
    private static async Task<IReadOnlyList<EconomicStopProposal>?> ReadProposalsAsync(
        NpgsqlCommand command, CancellationToken ct)
    {
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        var proposals = new List<EconomicStopProposal>();
        do
        {
            if (!reader.IsDBNull(0)) proposals.Add(ReadProposal(reader));
        } while (await reader.ReadAsync(ct));
        return proposals;
    }

    private static EconomicStopProposal ReadProposal(NpgsqlDataReader reader) => new(
        ReadVariant(reader), reader.GetGuid(10), reader.GetString(11), reader.GetString(12), reader.GetString(13),
        reader.GetString(14), reader.GetString(15), ReadText(reader, 16), reader.GetInt32(17), reader.GetDateTime(18),
        ReadNullable<Guid>(reader, 19), ReadNullable<Guid>(reader, 20), ReadNullable<DateTime>(reader, 21));
}
