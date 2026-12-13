using GYI.src.dataModels;
using Npgsql;
using NpgsqlTypes;
using System.Globalization;

namespace FYI.Managers.Database;

/// <summary>Persistence outcomes for economic stop submission, revision, and review.</summary>
/// <remarks>
/// <c>Closed</c> indicates a route that cannot accept the operation. <c>InvalidSegment</c> identifies
/// an unavailable directed leg. <c>Changed</c> rejects a stale or ineligible proposal state and
/// <c>Unchanged</c> identifies a revision with identical details. Resubmission can also fail
/// when the source's status or a previous resubmission makes it ineligible.
/// </remarks>
public enum ProposalWriteResult { Saved, NotFound, Closed, InvalidSegment, Changed, Unchanged, NotRejected, AlreadyResubmitted }

/// <summary>Reads and writes proposals, history snapshots, and operator inboxes in PostgreSQL.</summary>
/// <param name="dataSource">The shared connection pool for the application database.</param>
public sealed class EconomicStopsService(NpgsqlDataSource dataSource) : IEconomicStopStore
{
    private const string VariantColumns = """
        p.id, p.departure_stop_id, p.arrival_stop_id, p.name, p.description, p.latitude, p.longitude, p.price
        """;
    private const string ProposalColumns = VariantColumns + """
        , p.itinerary_id, i.title, p.departure_name, p.arrival_name, p.status,
          concat_ws(' ', submitter.firstname, submitter.lastname), p.rejection_reason, p.revision, p.updated_at,
          p.resubmitted_from_id
        """;
    private const string SegmentExists = """
        EXISTS (SELECT 1 FROM fyi.itinerary_segments s WHERE s.itinerary_id = p.itinerary_id
                AND s.departure_stop_id = p.departure_stop_id AND s.arrival_stop_id = p.arrival_stop_id)
        """;
    private const string SelectedSegment = """
        SELECT departure.name AS departure_name, arrival.name AS arrival_name
        FROM fyi.itinerary_segments s
        JOIN fyi.stop departure ON departure.id = s.departure_stop_id
        JOIN fyi.stop arrival ON arrival.id = s.arrival_stop_id
        WHERE s.itinerary_id = @id AND s.departure_stop_id = @departure AND s.arrival_stop_id = @arrival
        LIMIT 1
        """;

    /// <inheritdoc />
    public async Task<IReadOnlyList<OpenItinerary>> GetOpenItinerariesAsync(CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT DISTINCT itinerary_id, title FROM fyi.open_segments ORDER BY title, itinerary_id
            """);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var itineraries = new List<OpenItinerary>();
        while (await reader.ReadAsync(ct)) itineraries.Add(new(reader.GetGuid(0), reader.GetString(1)));
        return itineraries;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Opportunity>> FindOpportunitiesAsync(ActivityArea area, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            WITH distances AS MATERIALIZED (
                SELECT s.*, fyi.segment_distance_km(@lat, @lon, departure_lat, departure_lon,
                                                     arrival_lat, arrival_lon) AS distance_km
                FROM fyi.open_segments s
            )
            SELECT itinerary_id, title, departure_stop_id, departure_name, departure_lat::float8, departure_lon::float8,
                   arrival_stop_id, arrival_name, arrival_lat::float8, arrival_lon::float8, distance_km
            FROM distances WHERE distance_km <= @radius
            ORDER BY title, itinerary_id, segment_order
            """);
        BindArea(command, area);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var matches = new List<Opportunity>();
        var segments = new List<OpportunitySegment>();
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetGuid(0);
            if (matches.Count == 0 || matches[^1].Id != id)
            {
                segments = [];
                matches.Add(new(id, reader.GetString(1), segments));
            }
            segments.Add(new(reader.GetGuid(2), reader.GetString(3), reader.GetDouble(4), reader.GetDouble(5),
                reader.GetGuid(6), reader.GetString(7), reader.GetDouble(8), reader.GetDouble(9), reader.GetDouble(10)));
        }
        return matches;
    }

    /// <inheritdoc />
    public async Task SetActivityAreaAsync(Guid actor, ActivityArea? area, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(area is null
            ? "DELETE FROM fyi.economic_operator_area WHERE operator_id = @actor"
            : """
              INSERT INTO fyi.economic_operator_area (operator_id, latitude, longitude, radius_km)
              VALUES (@actor, @lat, @lon, @radius)
              ON CONFLICT (operator_id) DO UPDATE SET latitude = EXCLUDED.latitude,
                  longitude = EXCLUDED.longitude, radius_km = EXCLUDED.radius_km
              """);
        command.Parameters.AddWithValue("actor", actor);
        if (area is not null) BindArea(command, area);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static void BindArea(NpgsqlCommand command, ActivityArea area)
    {
        command.Parameters.AddWithValue("lat", area.Latitude);
        command.Parameters.AddWithValue("lon", area.Longitude);
        command.Parameters.AddWithValue("radius", area.RadiusKm);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EconomicStopProposal>> GetByOperatorAsync(Guid actor, CancellationToken ct)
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

    /// <inheritdoc />
    public async Task<IReadOnlyList<EconomicStopProposalHistoryEntry>?> GetHistoryAsync(
        Guid actor, Guid proposalId, CancellationToken ct)
    {
        // Project the live row and the archived JSON through the same proposal record shape.
        await using var command = dataSource.CreateCommand($"""
            WITH owned AS (
                SELECT p.* FROM fyi.economic_stop_proposal p
                WHERE p.id = @proposal AND p.operator_id = @actor
            ), versions AS (
                SELECT NULL::bigint AS event_id, to_jsonb(owned) AS snapshot FROM owned
                UNION ALL
                SELECT h.id, h.snapshot FROM fyi.economic_stop_proposal_history h
                JOIN owned ON owned.id = h.proposal_id
            )
            SELECT {VariantColumns}, p.departure_name, p.arrival_name, p.status, p.revision,
                   p.updated_at, p.rejection_reason
            FROM versions v
            CROSS JOIN LATERAL jsonb_populate_record(NULL::fyi.economic_stop_proposal, v.snapshot) p
            ORDER BY p.updated_at DESC, v.event_id DESC NULLS FIRST
            """);
        command.Parameters.AddWithValue("proposal", proposalId);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var history = new List<EconomicStopProposalHistoryEntry>();
        while (await reader.ReadAsync(ct))
            history.Add(new(ReadVariant(reader), reader.GetString(8), reader.GetString(9), reader.GetString(10),
                reader.GetInt32(11), reader.GetDateTime(12), ReadText(reader, 13)));
        return history.Count == 0 ? null : history;
    }

    /// <inheritdoc />
    public async Task<OperatorInbox> GetInboxAsync(Guid actor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT u.notifications_enabled, a.latitude, a.longitude, a.radius_km
            FROM fyi.users u LEFT JOIN fyi.economic_operator_area a ON a.operator_id = u.id
            WHERE u.id = @actor;
            SELECT cap FROM fyi.economic_operator_cap WHERE operator_id = @actor ORDER BY cap;
            SELECT n.id, n.itinerary_id, i.title, n.matching_caps, n.created_at, n.read_at IS NOT NULL,
                   i.status = 'confirmed' AND i.accepts_economic_stops
                     AND EXISTS (SELECT 1 FROM fyi.itinerary_segments s WHERE s.itinerary_id = i.id),
                   n.proposal_name, n.rejection_reason, n.proposal_id, n.outcome, n.departure_name, n.arrival_name,
                   n.matched_area
            FROM fyi.itinerary_notification n
            JOIN fyi.itinerary i ON i.id = n.itinerary_id
            WHERE n.operator_id = @actor
            ORDER BY n.created_at DESC, n.id
            """);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var found = await reader.ReadAsync(ct);
        var notificationsEnabled = found && reader.GetBoolean(0);
        ActivityArea? area = found && !reader.IsDBNull(1)
            ? new(reader.GetDouble(1), reader.GetDouble(2), reader.GetDouble(3)) : null;
        await reader.NextResultAsync(ct);
        var caps = new List<string>();
        while (await reader.ReadAsync(ct)) caps.Add(FormatCap(reader.GetInt32(0)));

        await reader.NextResultAsync(ct);
        var notifications = new List<ItineraryNotification>();
        while (await reader.ReadAsync(ct))
        {
            notifications.Add(new(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2),
                reader.GetFieldValue<int[]>(3).Select(FormatCap).ToArray(), reader.GetDateTime(4),
                reader.GetBoolean(5), reader.GetBoolean(6), ReadText(reader, 7), ReadText(reader, 8),
                reader.IsDBNull(9) ? null : reader.GetGuid(9),
                ReadText(reader, 10), ReadText(reader, 11), ReadText(reader, 12), reader.GetBoolean(13)));
        }
        return new(caps, notifications, notificationsEnabled, area);
    }

    /// <inheritdoc />
    public async Task SetActivityCapAsync(Guid actor, int cap, bool active, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(active
            ? "INSERT INTO fyi.economic_operator_cap (operator_id, cap) VALUES (@actor, @cap) ON CONFLICT DO NOTHING"
            : "DELETE FROM fyi.economic_operator_cap WHERE operator_id = @actor AND cap = @cap");
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("cap", cap);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <inheritdoc />
    public async Task<bool> ReadNotificationAsync(Guid actor, Guid id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE fyi.itinerary_notification SET read_at = coalesce(read_at, now())
            WHERE id = @id AND operator_id = @actor
            """);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("id", id);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <inheritdoc />
    public async Task<bool> SetNotificationsEnabledAsync(Guid actor, bool enabled, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("UPDATE fyi.users SET notifications_enabled = @enabled WHERE id = @actor");
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("enabled", enabled);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EconomicStopProposal>?> GetForEditorAsync(Guid editor, Guid id, CancellationToken ct)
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

    /// <inheritdoc />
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

    /// <inheritdoc />
    public Task<(ProposalWriteResult Result, Guid? Id)> SubmitAsync(Guid actor, EconomicStopInput input, CancellationToken ct) =>
        InsertProposalAsync(actor, input, null, ct);

    /// <inheritdoc />
    public Task<(ProposalWriteResult Result, Guid? Id)> ResubmitAsync(Guid actor, Guid proposalId,
        EconomicStopInput input, CancellationToken ct) => InsertProposalAsync(actor, input, proposalId, ct);

    private async Task<(ProposalWriteResult Result, Guid? Id)> InsertProposalAsync(Guid actor, EconomicStopInput input,
        Guid? sourceId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var open = await LockParticipationAsync(connection, transaction, input.ItineraryId, null, ct);
        if (open is null) return (ProposalWriteResult.NotFound, null);
        var alreadyResubmitted = false;
        if (sourceId is { } source)
        {
            // The itinerary lock serializes submissions and reviews before checking the source and its children.
            await using var original = new NpgsqlCommand("""
                SELECT p.status, EXISTS (
                    SELECT 1 FROM fyi.economic_stop_proposal child
                    WHERE child.resubmitted_from_id = p.id AND child.status <> 'rejected'
                )
                FROM fyi.economic_stop_proposal p
                WHERE p.id = @source AND p.operator_id = @actor AND p.itinerary_id = @id
                FOR SHARE OF p
                """, connection, transaction);
            original.Parameters.AddWithValue("source", source);
            original.Parameters.AddWithValue("actor", actor);
            original.Parameters.AddWithValue("id", input.ItineraryId);
            await using var reader = await original.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return (ProposalWriteResult.NotFound, null);
            if (reader.GetString(0) != "rejected") return (ProposalWriteResult.NotRejected, null);
            alreadyResubmitted = reader.GetBoolean(1);
        }
        if (!open.Value) return (ProposalWriteResult.Closed, null);
        if (alreadyResubmitted) return (ProposalWriteResult.AlreadyResubmitted, null);

        await using var insert = new NpgsqlCommand($"""
            INSERT INTO fyi.economic_stop_proposal (itinerary_id, operator_id, departure_stop_id, arrival_stop_id,
                departure_name, arrival_name, name, description, latitude, longitude, price, resubmitted_from_id)
            SELECT @id, @actor, @departure, @arrival, segment.departure_name, segment.arrival_name,
                   @name, @description, @latitude, @longitude, @price, @source
            FROM ({SelectedSegment}) segment
            RETURNING id
            """, connection, transaction);
        AddStopInput(insert, input);
        insert.Parameters.AddWithValue("actor", actor);
        insert.Parameters.AddWithValue("source", NpgsqlDbType.Uuid, (object?)sourceId ?? DBNull.Value);
        if (await insert.ExecuteScalarAsync(ct) is not Guid id) return (ProposalWriteResult.InvalidSegment, null);
        await transaction.CommitAsync(ct);
        return (ProposalWriteResult.Saved, id);
    }

    /// <inheritdoc />
    public async Task<ProposalWriteResult> ReviseAsync(Guid actor, Guid proposalId, int revision,
        EconomicStopInput input, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (await LockParticipationAsync(connection, transaction, input.ItineraryId, null, ct) is null)
            return ProposalWriteResult.NotFound;

        await using (var current = new NpgsqlCommand($"""
            SELECT {VariantColumns}, p.status, p.revision
            FROM fyi.economic_stop_proposal p
            WHERE p.id = @proposal AND p.operator_id = @actor AND p.itinerary_id = @id
            FOR UPDATE
            """, connection, transaction))
        {
            current.Parameters.AddWithValue("proposal", proposalId);
            current.Parameters.AddWithValue("actor", actor);
            current.Parameters.AddWithValue("id", input.ItineraryId);
            await using var reader = await current.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct)) return ProposalWriteResult.NotFound;
            if (reader.GetString(8) is not ("pending" or "approved") || reader.GetInt32(9) != revision)
                return ProposalWriteResult.Changed;
            if (ReadVariant(reader) == new EconomicStopVariant(proposalId, input.DepartureStopId,
                    input.ArrivalStopId, input.Name, input.Description, input.Latitude, input.Longitude, input.Price))
                return ProposalWriteResult.Unchanged;
        }

        await using var update = new NpgsqlCommand($"""
            UPDATE fyi.economic_stop_proposal p
            SET name = @name, description = @description, latitude = @latitude, longitude = @longitude,
                price = @price, departure_stop_id = @departure, arrival_stop_id = @arrival,
                departure_name = segment.departure_name, arrival_name = segment.arrival_name,
                status = 'pending', revision = p.revision + 1,
                reviewed_by = NULL, reviewed_at = NULL, rejection_reason = NULL
            FROM ({SelectedSegment}) segment
            WHERE p.id = @proposal
            """, connection, transaction);
        AddStopInput(update, input);
        update.Parameters.AddWithValue("proposal", proposalId);
        if (await update.ExecuteNonQueryAsync(ct) == 0) return ProposalWriteResult.InvalidSegment;
        await transaction.CommitAsync(ct);
        return ProposalWriteResult.Saved;
    }

    /// <inheritdoc />
    public async Task<ProposalWriteResult> WithdrawAsync(Guid actor, Guid proposalId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            WITH withdrawn AS (
                UPDATE fyi.economic_stop_proposal SET status = 'withdrawn'
                WHERE id = @proposal AND operator_id = @actor AND status <> 'removed'
                RETURNING id
            )
            SELECT EXISTS (SELECT 1 FROM withdrawn)
            FROM fyi.economic_stop_proposal WHERE id = @proposal AND operator_id = @actor
            """);
        command.Parameters.AddWithValue("proposal", proposalId);
        command.Parameters.AddWithValue("actor", actor);
        return await command.ExecuteScalarAsync(ct) switch
        {
            true => ProposalWriteResult.Saved,
            false => ProposalWriteResult.Changed,
            _ => ProposalWriteResult.NotFound
        };
    }

    /// <inheritdoc />
    public async Task<ProposalWriteResult> ReviewAsync(Guid editor, Guid id, Guid proposalId, int revision,
        bool approve, string? rejectionReason, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        var open = await LockParticipationAsync(connection, transaction, id, editor, ct);
        if (open is null) return ProposalWriteResult.NotFound;
        if (approve && !open.Value) return ProposalWriteResult.Closed;

        // Record the decision and its message together, preserving the reviewed segment across revisions.
        await using var update = new NpgsqlCommand($"""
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
            """, connection, transaction);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("proposal", proposalId);
        update.Parameters.AddWithValue("revision", revision);
        update.Parameters.AddWithValue("editor", editor);
        update.Parameters.AddWithValue("approve", approve);
        update.Parameters.AddWithValue("reason", NpgsqlDbType.Text, (object?)rejectionReason ?? DBNull.Value);
        update.Parameters.AddWithValue("status", approve ? "approved" : "rejected");
        if (await update.ExecuteScalarAsync(ct) is not true) return ProposalWriteResult.Changed;
        await transaction.CommitAsync(ct);
        return ProposalWriteResult.Saved;
    }

    /// <inheritdoc />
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

    private static void AddStopInput(NpgsqlCommand command, EconomicStopInput input)
    {
        command.Parameters.AddWithValue("id", input.ItineraryId);
        command.Parameters.AddWithValue("departure", input.DepartureStopId);
        command.Parameters.AddWithValue("arrival", input.ArrivalStopId);
        command.Parameters.AddWithValue("name", input.Name);
        command.Parameters.AddWithValue("description", input.Description);
        command.Parameters.AddWithValue("latitude", input.Latitude);
        command.Parameters.AddWithValue("longitude", input.Longitude);
        command.Parameters.AddWithValue("price", input.Price);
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

    private static string FormatCap(int cap) => cap.ToString("D5", CultureInfo.InvariantCulture);

    private static string? ReadText(NpgsqlDataReader reader, int index) =>
        reader.IsDBNull(index) ? null : reader.GetString(index);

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
        ReadVariant(reader), reader.GetGuid(8), reader.GetString(9), reader.GetString(10), reader.GetString(11),
        reader.GetString(12), reader.GetString(13), ReadText(reader, 14), reader.GetInt32(15), reader.GetDateTime(16),
        reader.IsDBNull(17) ? null : reader.GetGuid(17));
}
