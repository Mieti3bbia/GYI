using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;

namespace FYI.Managers.Database;

public enum ProposalWriteResult { Saved, NotFound, Closed, InvalidSegment, NotPending }

public sealed class EconomicStopsService(NpgsqlDataSource dataSource)
{
    private const string VariantColumns = """
        p.id, p.departure_stop_id, p.arrival_stop_id, p.name, p.description, p.latitude, p.longitude, p.price
        """;
    private const string ProposalColumns = VariantColumns + ", p.itinerary_id, i.title, p.departure_name, p.arrival_name, p.status";
    private const string SegmentExists = """
        EXISTS (SELECT 1 FROM fyi.itinerary_segments s WHERE s.itinerary_id = p.itinerary_id
                AND s.departure_stop_id = p.departure_stop_id AND s.arrival_stop_id = p.arrival_stop_id)
        """;

    public async Task<IReadOnlyList<OpenItinerary>> GetOpenItinerariesAsync(CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT i.id, i.title FROM fyi.itinerary i
            WHERE i.status = 'confirmed' AND i.accepts_economic_stops
              AND EXISTS (SELECT 1 FROM fyi.itinerary_segments s WHERE s.itinerary_id = i.id)
            ORDER BY i.title, i.id
            """);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var itineraries = new List<OpenItinerary>();
        while (await reader.ReadAsync(ct)) itineraries.Add(new(reader.GetGuid(0), reader.GetString(1)));
        return itineraries;
    }

    public async Task<IReadOnlyList<EconomicStopProposal>> GetByOperatorAsync(Guid actor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ProposalColumns} FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            WHERE p.operator_id = @actor ORDER BY p.created_at DESC, p.id
            """);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var proposals = new List<EconomicStopProposal>();
        while (await reader.ReadAsync(ct)) proposals.Add(ReadProposal(reader));
        return proposals;
    }

    public async Task<IReadOnlyList<EconomicStopProposal>?> GetForEditorAsync(Guid editor, Guid id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {ProposalColumns} FROM fyi.itinerary i
            LEFT JOIN fyi.economic_stop_proposal p ON p.itinerary_id = i.id
            WHERE i.id = @id AND i.created_by = @editor
            ORDER BY (p.status = 'pending') DESC, p.created_at DESC, p.id
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        var proposals = new List<EconomicStopProposal>();
        do
        {
            if (!reader.IsDBNull(0)) proposals.Add(ReadProposal(reader));
        } while (await reader.ReadAsync(ct));
        return proposals;
    }

    public async Task<IReadOnlyList<EconomicStopVariant>> GetPublicVariantsAsync(Guid id, CancellationToken ct)
    {
        // Closing participation affects submissions and approvals. Existing variants follow the published segment.
        await using var command = dataSource.CreateCommand($"""
            SELECT {VariantColumns} FROM fyi.economic_stop_proposal p
            JOIN fyi.itinerary i ON i.id = p.itinerary_id
            WHERE i.id = @id AND i.status = 'confirmed' AND p.status = 'approved' AND {SegmentExists}
            ORDER BY p.created_at, p.id
            """);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var variants = new List<EconomicStopVariant>();
        while (await reader.ReadAsync(ct)) variants.Add(ReadVariant(reader));
        return variants;
    }

    public async Task<(ProposalWriteResult Result, Guid? Id)> SubmitAsync(Guid actor, EconomicStopInput input, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var open = await LockParticipationAsync(connection, transaction, input.ItineraryId, null, ct);
        if (open is null) return (ProposalWriteResult.NotFound, null);
        if (!open.Value) return (ProposalWriteResult.Closed, null);

        await using var insert = new NpgsqlCommand("""
            INSERT INTO fyi.economic_stop_proposal (itinerary_id, operator_id, departure_stop_id, arrival_stop_id,
                departure_name, arrival_name, name, description, latitude, longitude, price)
            SELECT s.itinerary_id, @actor, s.departure_stop_id, s.arrival_stop_id,
                   departure.name, arrival.name, @name, @description, @latitude, @longitude, @price
            FROM fyi.itinerary_segments s
            JOIN fyi.stop departure ON departure.id = s.departure_stop_id
            JOIN fyi.stop arrival ON arrival.id = s.arrival_stop_id
            WHERE s.itinerary_id = @id AND s.departure_stop_id = @departure AND s.arrival_stop_id = @arrival
            LIMIT 1
            RETURNING id
            """, connection, transaction);
        insert.Parameters.AddWithValue("id", input.ItineraryId);
        insert.Parameters.AddWithValue("actor", actor);
        insert.Parameters.AddWithValue("departure", input.DepartureStopId);
        insert.Parameters.AddWithValue("arrival", input.ArrivalStopId);
        insert.Parameters.AddWithValue("name", input.Name);
        insert.Parameters.AddWithValue("description", input.Description);
        insert.Parameters.AddWithValue("latitude", input.Latitude);
        insert.Parameters.AddWithValue("longitude", input.Longitude);
        insert.Parameters.AddWithValue("price", input.Price);
        if (await insert.ExecuteScalarAsync(ct) is not Guid id) return (ProposalWriteResult.InvalidSegment, null);
        await transaction.CommitAsync(ct);
        return (ProposalWriteResult.Saved, id);
    }

    public async Task<ProposalWriteResult> ReviewAsync(Guid editor, Guid id, Guid proposalId, bool approve, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var open = await LockParticipationAsync(connection, transaction, id, editor, ct);
        if (open is null) return ProposalWriteResult.NotFound;
        if (approve && !open.Value) return ProposalWriteResult.Closed;

        await using var update = new NpgsqlCommand($"""
            UPDATE fyi.economic_stop_proposal p SET status = @status, reviewed_by = @editor, reviewed_at = now()
            WHERE p.id = @proposal AND p.itinerary_id = @id AND p.status = 'pending'
              AND (NOT @approve OR {SegmentExists})
            """, connection, transaction);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("proposal", proposalId);
        update.Parameters.AddWithValue("editor", editor);
        update.Parameters.AddWithValue("approve", approve);
        update.Parameters.AddWithValue("status", approve ? "approved" : "rejected");
        if (await update.ExecuteNonQueryAsync(ct) != 1) return ProposalWriteResult.NotPending;
        await transaction.CommitAsync(ct);
        return ProposalWriteResult.Saved;
    }

    public async Task<bool> RemoveAsync(Guid editor, Guid id, Guid proposalId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE fyi.economic_stop_proposal p SET status = 'removed'
            FROM fyi.itinerary i
            WHERE i.id = @id AND i.created_by = @editor
              AND p.itinerary_id = i.id AND p.id = @proposal AND p.status IN ('approved', 'removed')
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("proposal", proposalId);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    private static async Task<bool?> LockParticipationAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid id, Guid? editor, CancellationToken ct)
    {
        // The itinerary row also serializes closing participation, changing the route, and deleting it.
        await using var command = new NpgsqlCommand("""
            SELECT status = 'confirmed' AND accepts_economic_stops FROM fyi.itinerary
            WHERE id = @id AND (@editor IS NULL OR created_by = @editor) FOR UPDATE
            """, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", NpgsqlDbType.Uuid, (object?)editor ?? DBNull.Value);
        return (bool?)await command.ExecuteScalarAsync(ct);
    }

    private static EconomicStopVariant ReadVariant(NpgsqlDataReader reader) => new(
        reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3), reader.GetString(4),
        reader.GetDecimal(5), reader.GetDecimal(6), reader.GetDecimal(7));

    private static EconomicStopProposal ReadProposal(NpgsqlDataReader reader) => new(
        ReadVariant(reader), reader.GetGuid(8), reader.GetString(9), reader.GetString(10), reader.GetString(11), reader.GetString(12));
}
