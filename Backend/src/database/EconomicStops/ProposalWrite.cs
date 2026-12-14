using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;
using static FYI.Managers.Database.Postgres;
using static FYI.Managers.Database.ProposalRows;

namespace FYI.Managers.Database;

/// <summary>
/// Multi-step operations on one itinerary. Lock the itinerary before the proposal so concurrent
/// submissions, publication changes and reviews always acquire their locks in the same order.
/// </summary>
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

    /// <summary>A missing or foreign itinerary yields null. A closed itinerary still allows edits and rejection.</summary>
    internal async Task<bool?> LockParticipationAsync(Guid? editor, CancellationToken ct)
    {
        await using var command = transaction.Command("""
            SELECT status = 'confirmed' AND accepts_economic_stops FROM fyi.itinerary
            WHERE id = @id AND (@editor IS NULL OR created_by = @editor) FOR UPDATE
            """);
        command.Parameters.AddWithValue("id", itineraryId);
        command.Parameters.AddWithValue("editor", NpgsqlDbType.Uuid, (object?)editor ?? DBNull.Value);
        return (bool?)await command.ExecuteScalarAsync(ct);
    }

    internal sealed record ResubmissionSource(bool Rejected, bool HasNonRejectedChild);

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
                departure_name, arrival_name, name, description, latitude, longitude, price, resubmitted_from_id)
            SELECT @id, @actor, @departure, @arrival, segment.departure_name, segment.arrival_name,
                   @name, @description, @latitude, @longitude, @price, @source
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
                price = @price, departure_stop_id = @departure, arrival_stop_id = @arrival,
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
        if (reader.GetString(8) is not ("pending" or "approved") || reader.GetInt32(9) != revision)
            return ProposalWriteResult.Changed;
        return ReadVariant(reader) == input.AsVariant(proposalId)
            ? ProposalWriteResult.Unchanged
            : null;
    }

    /// <summary>The revision predicate prevents a decision on a version the operator has since changed.</summary>
    internal async Task<ProposalWriteResult> ReviewAsync(Guid editor, Guid proposalId, int revision,
        bool approve, string? rejectionReason, CancellationToken ct)
    {
        // Record the decision and its message together, preserving the reviewed segment across revisions.
        await using var update = transaction.Command($"""
            WITH reviewed AS (
                UPDATE fyi.economic_stop_proposal p
                SET status = @status, reviewed_by = @editor, reviewed_at = now(), rejection_reason = @reason
                WHERE p.id = @proposal AND p.itinerary_id = @id AND p.status = 'pending' AND p.revision = @revision
                  AND (NOT @approve OR {SegmentExists})
                RETURNING p.operator_id, p.itinerary_id, p.id, p.revision, p.status,
                          p.name, p.departure_name, p.arrival_name, p.rejection_reason
            ), notified AS (
                INSERT INTO fyi.itinerary_notification
                    (operator_id, itinerary_id, proposal_id, proposal_revision, outcome,
                     proposal_name, departure_name, arrival_name, rejection_reason, matching_caps)
                SELECT operator_id, itinerary_id, id, revision, status,
                       name, departure_name, arrival_name, rejection_reason, ARRAY[]::integer[]
                FROM reviewed
                ON CONFLICT (proposal_id, proposal_revision) WHERE proposal_id IS NOT NULL DO NOTHING
            )
            SELECT EXISTS (SELECT 1 FROM reviewed)
            """);
        update.Parameters.AddWithValue("id", itineraryId);
        update.Parameters.AddWithValue("proposal", proposalId);
        update.Parameters.AddWithValue("revision", revision);
        update.Parameters.AddWithValue("editor", editor);
        update.Parameters.AddWithValue("approve", approve);
        update.Parameters.AddWithValue("reason", NpgsqlDbType.Text, (object?)rejectionReason ?? DBNull.Value);
        update.Parameters.AddWithValue("status", approve ? "approved" : "rejected");
        return await update.ExecuteScalarAsync(ct) is true
            ? ProposalWriteResult.Saved
            : ProposalWriteResult.Changed;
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
    }
}
