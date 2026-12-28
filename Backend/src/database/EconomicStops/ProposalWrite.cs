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

    internal sealed record CopySource(Guid ItineraryId, EconomicStopVariant Stop);

    internal async Task<CopySource?> ReadCopySourceAsync(Guid actor, Guid source, CancellationToken ct)
    {
        await using var command = transaction.Command($"""
            SELECT {VariantColumns}, p.itinerary_id
            FROM fyi.economic_stop_proposal p
            WHERE p.id = @source AND p.operator_id = @actor
            FOR SHARE
            """);
        command.Parameters.AddWithValue("source", source);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await reader.ReadAsync(ct) ? new(reader.GetGuid(VariantColumnCount), ReadVariant(reader)) : null;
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

    internal async Task<Guid?> InsertAsync(Guid actor, EconomicStopInput input, CancellationToken ct,
        Guid? resubmittedFrom = null, Guid? copiedFrom = null)
    {
        await using var insert = transaction.Command($"""
            INSERT INTO fyi.economic_stop_proposal (itinerary_id, operator_id, departure_stop_id, arrival_stop_id,
                departure_name, arrival_name, name, description, latitude, longitude, price, pricing_type, resubmitted_from_id,
                availability, duration_minutes, cancellation_deadline_hours, copied_from_id)
            SELECT @id, @actor, @departure, @arrival, segment.departure_name, segment.arrival_name,
                   @name, @description, @latitude, @longitude, @price, @pricingType, @resubmittedFrom,
                   @availability, @duration, @deadline, @copiedFrom
            FROM ({SelectedSegment}) segment
            RETURNING id
            """);
        AddStopInput(insert, input);
        insert.Parameters.AddWithValue("actor", actor);
        insert.Parameters.AddWithValue("resubmittedFrom", NpgsqlDbType.Uuid, (object?)resubmittedFrom ?? DBNull.Value);
        insert.Parameters.AddWithValue("copiedFrom", NpgsqlDbType.Uuid, (object?)copiedFrom ?? DBNull.Value);
        return await insert.ExecuteScalarAsync(ct) as Guid?;
    }

    // Keep revision, moderation data and package eligibility intact. The history trigger records real changes.
    internal static async Task<bool> SetDeadlineAsync(NpgsqlTransaction tx, Guid actor, Guid proposalId,
        int? hours, CancellationToken ct)
    {
        await using var update = tx.Command("""
            UPDATE fyi.economic_stop_proposal SET cancellation_deadline_hours = @deadline
            WHERE id = @proposal AND operator_id = @actor
            """);
        update.Parameters.AddWithValue("proposal", proposalId);
        update.Parameters.AddWithValue("actor", actor);
        update.Parameters.AddWithValue("deadline", NpgsqlDbType.Integer, (object?)hours ?? DBNull.Value);
        return await update.ExecuteNonQueryAsync(ct) == 1;
    }

    internal async Task<ProposalWriteResult> ReviseAsync(Guid actor, Guid proposalId, int revision,
        EconomicStopInput input, CancellationToken ct)
    {
        var current = await ReadRevisionAsync(actor, proposalId, ct);
        if (current is null) return ProposalWriteResult.NotFound;
        var (stop, status, version) = current.Value;
        if (status is not ("pending" or "approved") || version != revision) return ProposalWriteResult.Changed;
        if (input.CancellationDeadlineHours is null && !input.ClearCancellationDeadline)
            input = input with { CancellationDeadlineHours = stop.CancellationDeadlineHours };
        if (input.MatchesReviewedContent(stop))
        {
            if (input.CancellationDeadlineHours == stop.CancellationDeadlineHours) return ProposalWriteResult.Unchanged;
            return await SetDeadlineAsync(transaction, actor, proposalId, input.CancellationDeadlineHours, ct)
                ? ProposalWriteResult.Saved : ProposalWriteResult.NotFound;
        }

        // The history trigger snapshots the old row. Keep the ID, bump the revision and clear any decision.
        await using var update = transaction.Command($"""
            UPDATE fyi.economic_stop_proposal p
            SET name = @name, description = @description, latitude = @latitude, longitude = @longitude,
                price = @price, pricing_type = @pricingType, availability = @availability, duration_minutes = @duration,
                cancellation_deadline_hours = @deadline,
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

    private async Task<(EconomicStopVariant Stop, string Status, int Revision)?> ReadRevisionAsync(
        Guid actor, Guid proposalId, CancellationToken ct)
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
        return await reader.ReadAsync(ct)
            ? (ReadVariant(reader), reader.GetString(VariantColumnCount), reader.GetInt32(VariantColumnCount + 1))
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
        command.Parameters.AddWithValue("pricingType", input.PricingType.ToString());
        command.Parameters.AddWithValue("availability", NpgsqlDbType.Jsonb,
            input.Availability is null ? DBNull.Value : JsonSerializer.Serialize(input.Availability, JsonOptions));
        command.Parameters.AddWithValue("duration", NpgsqlDbType.Integer, (object?)input.DurationMinutes ?? DBNull.Value);
        command.Parameters.AddWithValue("deadline", NpgsqlDbType.Integer, (object?)input.CancellationDeadlineHours ?? DBNull.Value);
    }
}
