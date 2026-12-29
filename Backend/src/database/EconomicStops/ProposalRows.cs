using System.Text.Json;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;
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
        p.pricing_type, p.availability, p.duration_minutes, p.cancellation_deadline_hours
        """;
    internal const int VariantColumnCount = 12;
    // History and proposal writes use only the base columns. Current views append live scores.
    internal const string RatedVariantColumns = VariantColumns + ", " + RatingRows.SummaryColumns;
    internal const int RatedVariantColumnCount = VariantColumnCount + 2;
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string ProposalColumns = RatedVariantColumns + """
        , p.itinerary_id, i.title, p.departure_name, p.arrival_name, p.status,
          concat_ws(' ', submitter.firstname, submitter.lastname), p.rejection_reason, p.revision, p.updated_at,
          p.resubmitted_from_id, p.copied_from_id, CASE WHEN p.copied_from_id IS NOT NULL THEN p.created_at END
        """;

    internal static EconomicStopVariant ReadVariant(NpgsqlDataReader reader)
    {
        var price = reader.GetDecimal(7);
        // Historical JSON snapshots created before US07 have no pricing_type. Keep them immutable.
        var pricingType = reader.IsDBNull(8)
            ? (price == 0 ? PricingType.Free : PricingType.Paid)
            : Enum.Parse<PricingType>(reader.GetString(8));
        return new(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3), reader.GetString(4),
            reader.GetDecimal(5), reader.GetDecimal(6), price, pricingType,
            ReadAvailability(reader, 9), ReadNullable<int>(reader, 10), ReadNullable<int>(reader, 11));
    }

    // SQL NULL means unspecified. An explicit JSON array may be empty but cannot be JSON null.
    private static EconomicStopTimeRange[]? ReadAvailability(NpgsqlDataReader reader, int column) =>
        reader.IsDBNull(column) ? null :
            JsonSerializer.Deserialize<EconomicStopTimeRange[]>(reader.GetString(column), JsonOptions)
                ?? throw new JsonException("Invalid proposal availability.");

    internal static EconomicStopVariant ReadRatedVariant(NpgsqlDataReader reader) => ReadVariant(reader) with
    {
        AverageScore = ReadNullable<decimal>(reader, VariantColumnCount),
        RatingCount = reader.GetInt32(VariantColumnCount + 1)
    };

    internal static async Task<IReadOnlyList<EconomicStopProposal>> GetByOperatorAsync(NpgsqlDataSource dataSource,
        Guid actor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ProposalColumns} FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            JOIN fyi.users submitter ON submitter.id = p.operator_id
            {RatingRows.SummaryJoin}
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
            {RatingRows.SummaryJoin}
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

    private static EconomicStopProposal ReadProposal(NpgsqlDataReader reader)
    {
        const int offset = RatedVariantColumnCount;
        return new(ReadRatedVariant(reader), reader.GetGuid(offset), reader.GetString(offset + 1),
            reader.GetString(offset + 2), reader.GetString(offset + 3), reader.GetString(offset + 4),
            reader.GetString(offset + 5), ReadText(reader, offset + 6), reader.GetInt32(offset + 7),
            reader.GetDateTime(offset + 8), ReadNullable<Guid>(reader, offset + 9),
            ReadNullable<Guid>(reader, offset + 10), ReadNullable<DateTime>(reader, offset + 11));
    }
}
