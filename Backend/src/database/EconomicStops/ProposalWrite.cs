using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;
using System.Text.Json;
using static FYI.Managers.Database.Postgres;
using static FYI.Managers.Database.ProposalRows;

namespace FYI.Managers.Database;

/// <summary>Persists submissions and revisions after ProposalService has locked the itinerary.</summary>
internal sealed class ProposalWrite(NpgsqlTransaction transaction, Guid itineraryId)
{
    // Use the same directed pair to validate the segment and capture both endpoint labels.
    private const string SelectedSegment = """
        SELECT departure.name AS departure_name, arrival.name AS arrival_name
        FROM fyi.itinerary_segments s
        JOIN fyi.stop departure ON departure.id = s.departure_stop_id
        JOIN fyi.stop arrival ON arrival.id = s.arrival_stop_id
        WHERE s.itinerary_id = @id AND s.departure_stop_id = @departure AND s.arrival_stop_id = @arrival
        LIMIT 1
        """;

    internal sealed record ResubmissionSource(bool Rejected, bool HasNonRejectedChild);

    internal sealed record CopySource(Guid ItineraryId, Guid Departure, Guid Arrival);

    internal async Task<CopySource?> ReadCopySourceAsync(Guid actor, Guid source, CancellationToken ct)
    {
        await using var command = transaction.Command("""
            SELECT itinerary_id, departure_stop_id, arrival_stop_id
            FROM fyi.economic_stop_proposal
            WHERE id = @source AND operator_id = @actor
            FOR SHARE
            """);
        command.Parameters.AddWithValue("source", source);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2)) : null;
    }

    internal async Task<Guid?> CopyAsync(Guid actor, Guid source, Guid departure, Guid arrival, CancellationToken ct)
    {
        await using var command = transaction.Command($"""
            INSERT INTO fyi.economic_stop_proposal (itinerary_id, operator_id, departure_stop_id, arrival_stop_id,
                departure_name, arrival_name, name, description, latitude, longitude, price, availability,
                duration_minutes, copied_from_id)
            SELECT @id, @actor, @departure, @arrival, segment.departure_name, segment.arrival_name,
                   p.name, p.description, p.latitude, p.longitude, p.price, p.availability, p.duration_minutes, p.id
            FROM fyi.economic_stop_proposal p
            CROSS JOIN ({SelectedSegment}) segment
            WHERE p.id = @source AND p.operator_id = @actor
            RETURNING id
            """);
        command.Parameters.AddWithValue("id", itineraryId);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("source", source);
        command.Parameters.AddWithValue("departure", departure);
        command.Parameters.AddWithValue("arrival", arrival);
        return await command.ExecuteScalarAsync(ct) as Guid?;
    }

    /// <summary>Resubmission keeps a rejected source and creates a separate child on the same route.</summary>
    internal async Task<ResubmissionSource?> ReadSourceAsync(Guid actor, Guid source, CancellationToken ct)
    {
        await using var original = transaction.Command("""
            SELECT p.status, EXISTS (
                SELECT 1 FROM fyi.economic_stop_proposal child
                WHERE child.resubmitted_from_id = p.id AND child.status <> 'rejected'
            )
            FROM fyi.economic_stop_proposal p
            WHERE p.id = @source AND p.operator_id = @actor AND p.itinerary_id = @id
            FOR SHARE OF p
            """);
        original.Parameters.AddWithValue("source", source);
        original.Parameters.AddWithValue("actor", actor);
        original.Parameters.AddWithValue("id", itineraryId);
        await using var reader = await original.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct)
            ? new ResubmissionSource(reader.GetString(0) == "rejected", reader.GetBoolean(1))
            : null;
    }

    internal async Task<Guid?> InsertAsync(Guid actor, EconomicStopInput input, Guid? sourceId,
        CancellationToken ct)
    {
        await using var insert = transaction.Command($"""
            INSERT INTO fyi.economic_stop_proposal (itinerary_id, operator_id, departure_stop_id, arrival_stop_id,
                departure_name, arrival_name, name, description, latitude, longitude, price, resubmitted_from_id,
                availability, duration_minutes)
            SELECT @id, @actor, @departure, @arrival, segment.departure_name, segment.arrival_name,
                   @name, @description, @latitude, @longitude, @price, @source, @availability, @duration
            FROM ({SelectedSegment}) segment
            RETURNING id
            """);
        AddStopInput(insert, input);
        insert.Parameters.AddWithValue("actor", actor);
        insert.Parameters.AddWithValue("source", NpgsqlDbType.Uuid, (object?)sourceId ?? DBNull.Value);
        return await insert.ExecuteScalarAsync(ct) as Guid?;
    }

    internal async Task<ProposalWriteResult> ReviseAsync(Guid actor, Guid proposalId, int revision,
        EconomicStopInput input, CancellationToken ct)
    {
        var result = await CheckRevisionAsync(actor, proposalId, revision, input, ct);
        if (result.HasValue) return result.Value;

        // The history trigger snapshots the old row. Keep the ID, bump the revision and clear any decision.
        await using var update = transaction.Command($"""
            UPDATE fyi.economic_stop_proposal p
            SET name = @name, description = @description, latitude = @latitude, longitude = @longitude,
                price = @price, availability = @availability, duration_minutes = @duration,
                departure_stop_id = @departure, arrival_stop_id = @arrival,
                departure_name = segment.departure_name, arrival_name = segment.arrival_name,
                status = 'pending', revision = p.revision + 1,
                reviewed_by = NULL, reviewed_at = NULL, rejection_reason = NULL
            FROM ({SelectedSegment}) segment
            WHERE p.id = @proposal
            """);
        AddStopInput(update, input);
        update.Parameters.AddWithValue("proposal", proposalId);
        return await update.ExecuteNonQueryAsync(ct) == 1
            ? ProposalWriteResult.Saved
            : ProposalWriteResult.InvalidSegment;
    }

    private async Task<ProposalWriteResult?> CheckRevisionAsync(Guid actor, Guid proposalId, int revision,
        EconomicStopInput input, CancellationToken ct)
    {
        await using var current = transaction.Command($"""
            SELECT {VariantColumns}, p.status, p.revision
            FROM fyi.economic_stop_proposal p
            WHERE p.id = @proposal AND p.operator_id = @actor AND p.itinerary_id = @id
            FOR UPDATE
            """);
        current.Parameters.AddWithValue("proposal", proposalId);
        current.Parameters.AddWithValue("actor", actor);
        current.Parameters.AddWithValue("id", itineraryId);
        await using var reader = await current.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return ProposalWriteResult.NotFound;
        if (reader.GetString(10) is not ("pending" or "approved") || reader.GetInt32(11) != revision)
            return ProposalWriteResult.Changed;
        var currentVariant = ReadVariant(reader);
        var newVariant = input.AsVariant(proposalId);
        var sameAvailability = currentVariant.Availability is null
            ? newVariant.Availability is null
            : newVariant.Availability is not null && currentVariant.Availability.SequenceEqual(newVariant.Availability);
        return sameAvailability && (currentVariant with { Availability = null }) == (newVariant with { Availability = null })
            ? ProposalWriteResult.Unchanged
            : null;
    }

    private void AddStopInput(NpgsqlCommand command, EconomicStopInput input)
    {
        command.Parameters.AddWithValue("id", itineraryId);
        command.Parameters.AddWithValue("departure", input.DepartureStopId);
        command.Parameters.AddWithValue("arrival", input.ArrivalStopId);
        command.Parameters.AddWithValue("name", input.Name);
        command.Parameters.AddWithValue("description", input.Description);
        command.Parameters.AddWithValue("latitude", input.Latitude);
        command.Parameters.AddWithValue("longitude", input.Longitude);
        command.Parameters.AddWithValue("price", input.Price);
        command.Parameters.AddWithValue("availability", NpgsqlDbType.Jsonb,
            input.Availability is null ? DBNull.Value : JsonSerializer.Serialize(input.Availability, JsonOptions));
        command.Parameters.AddWithValue("duration", NpgsqlDbType.Integer, (object?)input.DurationMinutes ?? DBNull.Value);
    }
}
