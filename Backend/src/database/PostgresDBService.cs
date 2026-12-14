using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;
using NpgsqlTypes;
using System.Data;
using System.Globalization;

namespace FYI.Managers.Database;

/// <summary>
/// Stores itineraries and catalog stops in the <c>fyi</c> schema.
/// </summary>
/// <remarks>
/// Queries map database columns to model properties explicitly and treat fixed stops as
/// selectable only while they remain accepted, well formed, and within valid coordinate bounds.
/// </remarks>
public sealed class PostgresDBService(NpgsqlDataSource dataSource) : IItineraryStore
{
    private const string Accepted = nameof(PublicationStatusEnum.Accepted);
    private static readonly string Pending = ToDatabaseStatus(ItineraryStatus.Pending);
    private static readonly string Confirmed = ToDatabaseStatus(ItineraryStatus.Confirmed);
    private const string StopColumns = """
        s.id, s.name, s.description, s.coordinatey, s.coordinatex, s.municipality, s.province,
        s.source_url, s.status, s.is_fixed, s.cap, s.price, s.proposed_by, s.created_at,
        s.updated_at, s.approved_by, s.approved_at, s.cover_image_url
        """;
    private const string ValidFixedStop = """
        s.is_fixed AND s.status = @accepted AND s.coordinatey BETWEEN -90 AND 90
        AND s.coordinatex BETWEEN -180 AND 180 AND btrim(s.name) <> '' AND btrim(s.description) <> ''
        """;
    private const string StopIdentity = "lower(btrim(s.name)), s.coordinatex, s.coordinatey";
    private const string VisibleItinerary = """
        ((i.status = @confirmed AND @editor IS NULL)
         OR (i.created_by = @editor AND i.status IN (@pending, @confirmed)))
        """;

    /// <inheritdoc />
    public async Task<Stop?> CreateCatalogStopAsync(Guid editor, DraftStopDetails details, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        try
        {
            return await InsertStopAsync(connection, null, null, editor, details, ct);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Stop>> GetStopsAsync(bool fixedOnly, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand($"""
            SELECT {StopColumns} FROM fyi.stop s
            WHERE s.draft_itinerary_id IS NULL
              AND (NOT @fixedOnly OR ({ValidFixedStop}))
            ORDER BY s.province, s.municipality, s.name, s.id
            """);
        command.Parameters.AddWithValue("accepted", Accepted);
        command.Parameters.AddWithValue("fixedOnly", fixedOnly);

        await using var reader = await command.ExecuteReaderAsync(ct);
        var stops = new List<Stop>();
        while (await reader.ReadAsync(ct))
        {
            stops.Add(ReadStop(reader, 0));
        }
        return stops;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ItineraryListing>> GetItinerariesAsync(
        Guid? editor, CancellationToken ct, string? query = null, string? theme = null)
    {
        var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // Search the full text before shortening the preview. strpos treats % and _ literally.
        await using var command = dataSource.CreateCommand($"""
            SELECT i.id, i.title, i.status, i.theme,
                   CASE WHEN length(i.description) > 160 THEN left(i.description, 159) || '…'
                        ELSE i.description END
            FROM fyi.itinerary i
            WHERE {VisibleItinerary}
              AND (@theme = '' OR lower(i.theme) = lower(@theme))
              AND NOT EXISTS (
                  SELECT 1 FROM unnest(@words) AS terms(word)
                  WHERE strpos(lower(i.title), lower(word)) = 0
                    AND strpos(lower(i.description), lower(word)) = 0
              )
            ORDER BY i.created_at DESC NULLS LAST, i.id
            """);
        AddEditorScope(command, editor);
        command.Parameters.AddWithValue("confirmed", Confirmed);
        command.Parameters.AddWithValue("theme", theme?.Trim() ?? "");
        command.Parameters.AddWithValue("words", words);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var itineraries = new List<ItineraryListing>();
        while (await reader.ReadAsync(ct))
        {
            itineraries.Add(new(reader.GetGuid(0), reader.GetString(1), ReadItineraryStatus(reader, 2),
                ItineraryThemes.Parse(ReadText(reader, 3)), reader.GetString(4)));
        }
        return itineraries;
    }

    /// <inheritdoc />
    public async Task<Itinerary?> GetItineraryAsync(Guid? editor, Guid id, CancellationToken ct)
    {
        const int stopColumn = 11;
        await using var command = dataSource.CreateCommand($"""
            SELECT i.title, i.theme, i.description, i.geographic_area, i.is_customizable, i.created_at,
                   i.updated_by, i.updated_at, i.status, i.created_by,
                   i.accepts_economic_stops, {StopColumns}
            FROM fyi.itinerary i
            LEFT JOIN fyi.itinerary_stops links ON links.itinerary_id = i.id
            LEFT JOIN fyi.stop s ON s.id = links.stop_id
            WHERE i.id = @id AND {VisibleItinerary}
            ORDER BY links."order", links.id
            """);
        AddEditorScope(command, editor);
        command.Parameters.AddWithValue("confirmed", Confirmed);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        var itinerary = new Itinerary
        {
            Id = id,
            Title = reader.GetString(0),
            Theme = ItineraryThemes.Parse(ReadText(reader, 1)),
            Description = reader.GetString(2),
            GeographicArea = ReadText(reader, 3),
            IsCustomizable = reader.GetBoolean(4),
            CreatedAt = ReadNullable<DateTime>(reader, 5),
            UpdatedBy = ReadNullable<Guid>(reader, 6),
            UpdatedAt = ReadNullable<DateTime>(reader, 7),
            Status = ReadItineraryStatus(reader, 8),
            CreatedBy = ReadNullable<Guid>(reader, 9),
            AcceptsEconomicStops = reader.GetBoolean(10)
        };
        do
        {
            if (!reader.IsDBNull(stopColumn))
            {
                itinerary.Stops.Add(ReadStop(reader, stopColumn));
            }
        } while (await reader.ReadAsync(ct));

        return itinerary;
    }

    /// <inheritdoc />
    public async Task<ItineraryWriteResult> DeleteItineraryAsync(Guid editor, Guid id, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var itinerary = new NpgsqlCommand("""
            SELECT 1 FROM fyi.itinerary WHERE id = @id AND created_by = @editor FOR UPDATE
            """, connection, transaction);
        itinerary.Parameters.AddWithValue("id", id);
        itinerary.Parameters.AddWithValue("editor", editor);
        if (await itinerary.ExecuteScalarAsync(ct) is null) return ItineraryWriteResult.NotFound;

        await using var delete = new NpgsqlCommand("""
            DELETE FROM fyi.itinerary_stops WHERE itinerary_id = @id;
            DELETE FROM fyi.stop WHERE draft_itinerary_id = @id;
            DELETE FROM fyi.itinerary WHERE id = @id;
            """, connection, transaction);
        delete.Parameters.AddWithValue("id", id);
        try
        {
            await delete.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
            return ItineraryWriteResult.Saved;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return ItineraryWriteResult.HasDependencies;
        }
    }

    /// <inheritdoc />
    public Task<(ItineraryWriteResult Result, Guid Id)> CreateItineraryAsync(Guid editor,
        ItineraryFields fields, DraftStopChange[] stops, bool acceptsEconomicStops, CancellationToken ct) =>
        SaveNewDraftAsync(editor, fields, stops, acceptsEconomicStops, sourceId: null, ct);

    /// <inheritdoc />
    public Task<(ItineraryWriteResult Result, Guid Id)> DuplicateItineraryAsync(Guid editor, Guid sourceId,
        ItineraryFields fields, DraftStopChange[] stops, CancellationToken ct) =>
        SaveNewDraftAsync(editor, fields, stops, acceptsEconomicStops: false, sourceId, ct);

    private async Task<(ItineraryWriteResult Result, Guid Id)> SaveNewDraftAsync(Guid editor,
        ItineraryFields fields, DraftStopChange[] stops, bool acceptsEconomicStops, Guid? sourceId, CancellationToken ct)
    {
        if (HasDuplicateStopIds(stops)) return (ItineraryWriteResult.DuplicateStops, default);
        var id = Guid.NewGuid();
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        if (sourceId is Guid originalId)
        {
            // Hold the source in place while validating its private stops and saving the new route.
            await using var source = new NpgsqlCommand($"""
                SELECT 1 FROM fyi.itinerary i WHERE i.id = @id AND {VisibleItinerary} FOR SHARE
                """, connection, transaction);
            source.Parameters.AddWithValue("id", originalId);
            source.Parameters.AddWithValue("confirmed", Confirmed);
            AddEditorScope(source, editor);
            if (await source.ExecuteScalarAsync(ct) is null)
                return (ItineraryWriteResult.NotFound, default);
        }

        await using var command = new NpgsqlCommand("""
            INSERT INTO fyi.itinerary
                (id, title, theme, description, geographic_area, status, is_customizable,
                 accepts_economic_stops, created_by, created_at)
            VALUES (@id, @title, @theme, @description, @area, @pending, false, @accepts, @editor,
                    CURRENT_TIMESTAMP AT TIME ZONE 'UTC')
            """, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        AddItineraryFields(command, fields);
        command.Parameters.AddWithValue("accepts", acceptsEconomicStops);
        AddEditorScope(command, editor);
        await command.ExecuteNonQueryAsync(ct);

        var selection = await WriteStopsAsync(connection, transaction, id, editor, stops, ct, sourceId);
        if (selection != ItineraryWriteResult.Saved) return (selection, default);
        if (await HasDuplicateItineraryAsync(connection, transaction, id, ct))
            return (ItineraryWriteResult.DuplicateItinerary, default);
        await transaction.CommitAsync(ct);
        return (ItineraryWriteResult.Saved, id);
    }

    /// <inheritdoc />
    public async Task<ItineraryWriteResult> ProposeRevisionAsync(Guid editor, Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct)
    {
        if (HasDuplicateStopIds(stops)) return ItineraryWriteResult.DuplicateStops;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await using var itinerary = new NpgsqlCommand("""
            SELECT status, title, theme, description, geographic_area, accepts_economic_stops
            FROM fyi.itinerary WHERE id = @id AND created_by = @editor FOR UPDATE
            """, connection, transaction);
        itinerary.Parameters.AddWithValue("id", id);
        itinerary.Parameters.AddWithValue("editor", editor);
        bool fieldsChanged;
        bool wasOpen;
        await using (var reader = await itinerary.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return ItineraryWriteResult.NotFound;
            if (reader.GetString(0) != Confirmed) return ItineraryWriteResult.NotPublished;
            fieldsChanged = fields is not null && (fields.Title != reader.GetString(1) ||
                fields.Theme != ItineraryThemes.Parse(ReadText(reader, 2)) || fields.Description != reader.GetString(3) ||
                fields.GeographicArea != ReadText(reader, 4));
            wasOpen = reader.GetBoolean(5);
        }

        if (stops.Any(stop => stop.StopId.HasValue && stop.Details is not null)) return ItineraryWriteResult.InvalidRevision;
        // Compare the ordered IDs while the itinerary is locked so a participation-only change keeps its state.
        var originalOrder = await ReadStopOrderAsync(connection, transaction, id, ct);
        var routeChanged = !stops.Select(stop => stop.StopId).SequenceEqual(originalOrder.Select(stopId => (Guid?)stopId));
        if (!routeChanged && !fieldsChanged && acceptsEconomicStops is null) return ItineraryWriteResult.InvalidRevision;
        if (routeChanged)
        {
            var result = await WriteStopsAsync(connection, transaction, id, editor, stops, ct);
            if (result != ItineraryWriteResult.Saved) return result;
        }

        var status = routeChanged || fieldsChanged ? Pending : Confirmed;
        var accepts = acceptsEconomicStops ?? (!routeChanged && wasOpen);
        var update = await UpdateItineraryAsync(connection, transaction, id, editor,
            fieldsChanged ? fields : null, accepts, status, ct);
        if (update != ItineraryWriteResult.Saved) return update;
        if ((routeChanged || fieldsChanged) && await HasDuplicateItineraryAsync(connection, transaction, id, ct))
            return ItineraryWriteResult.DuplicateItinerary;
        await transaction.CommitAsync(ct);
        return ItineraryWriteResult.Saved;
    }

    private static async Task<Stop> InsertStopAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid? id, Guid editor,
        DraftStopDetails details, CancellationToken ct)
    {
        var stopId = Guid.NewGuid();
        await using var command = new NpgsqlCommand($"""
            INSERT INTO fyi.stop AS s
                (id, draft_itinerary_id, name, description, coordinatex, coordinatey,
                 municipality, province, source_url, cover_image_url,
                 status, is_fixed, cap, price, proposed_by, approved_by, created_at, approved_at)
            VALUES (@stopId, @id, @name, @description, @longitude, @latitude,
                    @municipality, @province, @sourceUrl, @coverImageUrl,
                    @accepted, true, @cap, @price, @editor, @editor,
                    CURRENT_TIMESTAMP AT TIME ZONE 'UTC', CURRENT_TIMESTAMP AT TIME ZONE 'UTC')
            RETURNING {StopColumns}
            """, connection, transaction);
        command.Parameters.AddWithValue("stopId", stopId);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, (object?)id ?? DBNull.Value);
        command.Parameters.AddWithValue("name", details.Name!.Trim());
        command.Parameters.AddWithValue("description", details.Description!.Trim());
        command.Parameters.AddWithValue("longitude", details.Longitude!.Value);
        command.Parameters.AddWithValue("latitude", details.Latitude!.Value);
        command.Parameters.AddWithValue("cap", decimal.Parse(details.Cap!, CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("price", details.Price!.Value);
        command.Parameters.AddWithValue("municipality", details.Municipality!.Trim());
        command.Parameters.AddWithValue("province", details.Province!.Trim());
        command.Parameters.AddWithValue("sourceUrl", NpgsqlDbType.Varchar,
            string.IsNullOrWhiteSpace(details.SourceUrl) ? DBNull.Value : details.SourceUrl.Trim());
        command.Parameters.AddWithValue("coverImageUrl", NpgsqlDbType.Varchar,
            string.IsNullOrWhiteSpace(details.CoverImageUrl) ? DBNull.Value : details.CoverImageUrl.Trim());
        command.Parameters.AddWithValue("accepted", Accepted);
        command.Parameters.AddWithValue("editor", editor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        return ReadStop(reader, 0);
    }

    /// <inheritdoc />
    public async Task<ItineraryWriteResult> UpdateDraftAsync(Guid editor, Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct)
    {
        if (HasDuplicateStopIds(stops)) return ItineraryWriteResult.DuplicateStops;
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var update = await UpdateItineraryAsync(connection, transaction, id, editor,
            fields, acceptsEconomicStops, revisedStatus: null, ct);
        if (update != ItineraryWriteResult.Saved) return update;

        var selection = await WriteStopsAsync(connection, transaction, id, editor, stops, ct);
        if (selection != ItineraryWriteResult.Saved) return selection;
        if (await HasDuplicateItineraryAsync(connection, transaction, id, ct))
            return ItineraryWriteResult.DuplicateItinerary;
        await transaction.CommitAsync(ct);
        return ItineraryWriteResult.Saved;
    }

    private static async Task<ItineraryWriteResult> UpdateItineraryAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, Guid editor,
        ItineraryFields? fields, bool? acceptsEconomicStops, string? revisedStatus, CancellationToken ct)
    {
        var statusAssignment = revisedStatus is null ? "" : "status = @revisedStatus,";
        await using var update = new NpgsqlCommand($"""
            UPDATE fyi.itinerary
            SET {(fields is null ? "" : ItineraryFieldsAssignment)} {statusAssignment}
                accepts_economic_stops = coalesce(@accepts, accepts_economic_stops),
                updated_by = @editor, updated_at = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            WHERE id = @id AND created_by = @editor AND status = @currentStatus
            """, connection, transaction);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("editor", editor);
        update.Parameters.AddWithValue("currentStatus", revisedStatus is null ? Pending : Confirmed);
        update.Parameters.AddWithValue("accepts", NpgsqlDbType.Boolean, (object?)acceptsEconomicStops ?? DBNull.Value);
        if (revisedStatus is not null) update.Parameters.AddWithValue("revisedStatus", revisedStatus);
        if (fields is not null) AddItineraryFields(update, fields);
        return await update.ExecuteNonQueryAsync(ct) == 0
            ? ItineraryWriteResult.NotFound : ItineraryWriteResult.Saved;
    }

    /// <summary>Replaces stop links, obsoletes proposals on lost segments, and clears abandoned private stops.</summary>
    /// <remarks>The caller owns the transaction so these changes commit with the itinerary's fields and status.</remarks>
    private static async Task<ItineraryWriteResult> WriteStopsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, Guid editor,
        DraftStopChange[] stops, CancellationToken ct, Guid? sourceId = null)
    {
        if (stops.Length < 2) return ItineraryWriteResult.IncompleteItinerary;

        var existingIds = stops.Where(stop => stop.StopId.HasValue).Select(stop => stop.StopId!.Value).ToArray();
        if (!await LockFixedStopsAsync(connection, transaction, id, existingIds, ct, sourceId))
            return ItineraryWriteResult.UnavailableStops;

        var copiedStops = sourceId.HasValue
            ? await CopyPrivateStopsAsync(connection, transaction, id, editor, sourceId.Value,
                stops.Where(stop => stop.Details is null).Select(stop => stop.StopId!.Value).ToArray(), ct)
            : null;
        var stopIds = new Guid[stops.Length];
        for (var index = 0; index < stops.Length; index++)
        {
            var stop = stops[index];
            var existingId = stop.StopId.GetValueOrDefault();
            stopIds[index] = stop.Details is null
                ? copiedStops?.GetValueOrDefault(existingId, existingId) ?? existingId
                : (await InsertStopAsync(connection, transaction, id, editor, stop.Details, ct)).Id;
        }
        if (!await HasDistinctStopsAsync(connection, transaction, stopIds, ct))
            return ItineraryWriteResult.DuplicateStops;

        await using var replaceStops = new NpgsqlCommand("""
            DELETE FROM fyi.itinerary_stops WHERE itinerary_id = @id;
            INSERT INTO fyi.itinerary_stops (itinerary_id, stop_id, "order", created_by, created_at)
            SELECT @id, stop_id, position, @editor, CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            FROM unnest(@stops) WITH ORDINALITY AS links(stop_id, position);
            UPDATE fyi.economic_stop_proposal p SET status = 'obsolete'
            WHERE p.itinerary_id = @id AND p.status IN ('pending', 'approved')
              AND NOT EXISTS (SELECT 1 FROM fyi.itinerary_segments s WHERE s.itinerary_id = p.itinerary_id
                              AND s.departure_stop_id = p.departure_stop_id AND s.arrival_stop_id = p.arrival_stop_id);
            DELETE FROM fyi.stop s
            WHERE s.draft_itinerary_id = @id
              AND NOT EXISTS (SELECT 1 FROM fyi.itinerary_stops links WHERE links.stop_id = s.id)
            """, connection, transaction);
        replaceStops.Parameters.AddWithValue("id", id);
        replaceStops.Parameters.AddWithValue("editor", editor);
        replaceStops.Parameters.AddWithValue("stops", stopIds);
        await replaceStops.ExecuteNonQueryAsync(ct);
        return ItineraryWriteResult.Saved;
    }

    /// <summary>Gives the new draft its own rows for private stops while preserving their stored details.</summary>
    private static async Task<Dictionary<Guid, Guid>> CopyPrivateStopsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, Guid editor, Guid sourceId,
        Guid[] selectedIds, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            WITH copies AS (
                SELECT s.*, gen_random_uuid() AS copy_id FROM fyi.stop s
                WHERE draft_itinerary_id = @source AND id = ANY(@stops)
            ), saved AS (
                INSERT INTO fyi.stop
                    (id, draft_itinerary_id, name, description, coordinatex, coordinatey,
                     municipality, province, source_url, cover_image_url, status, is_fixed, cap, price,
                     proposed_by, approved_by, created_at, approved_at)
                SELECT copy_id, @id, name, description, coordinatex, coordinatey,
                       municipality, province, source_url, cover_image_url, status, is_fixed, cap, price,
                       @editor, @editor, CURRENT_TIMESTAMP AT TIME ZONE 'UTC', CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
                FROM copies RETURNING id
            )
            SELECT copies.id, saved.id FROM copies JOIN saved ON saved.id = copies.copy_id
            """, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("source", sourceId);
        command.Parameters.AddWithValue("stops", selectedIds);
        var copiedStops = new Dictionary<Guid, Guid>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            copiedStops.Add(reader.GetGuid(0), reader.GetGuid(1));
        return copiedStops;
    }

    /// <inheritdoc />
    public async Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid editor, Guid id, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await using var draft = new NpgsqlCommand("""
            SELECT status, btrim(title) <> '' AND theme IS NOT NULL AND btrim(description) <> ''
            FROM fyi.itinerary
            WHERE id = @id AND created_by = @editor AND status IN (@pending, @confirmed)
            FOR UPDATE
            """, connection, transaction);
        AddEditorScope(draft, editor);
        draft.Parameters.AddWithValue("id", id);
        draft.Parameters.AddWithValue("confirmed", Confirmed);
        await using (var reader = await draft.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return ItineraryWriteResult.NotFound;
            if (ReadItineraryStatus(reader, 0) == ItineraryStatus.Confirmed) return ItineraryWriteResult.Saved;
            if (!reader.GetBoolean(1)) return ItineraryWriteResult.IncompleteItinerary;
        }

        var ids = await ReadStopOrderAsync(connection, transaction, id, ct);
        if (ids.Distinct().Count() < 2)
            return ItineraryWriteResult.IncompleteItinerary;
        if (!await LockFixedStopsAsync(connection, transaction, id, ids, ct))
            return ItineraryWriteResult.UnavailableStops;
        if (!await HasDistinctStopsAsync(connection, transaction, ids, ct))
            return ItineraryWriteResult.IncompleteItinerary;
        if (await HasDuplicateItineraryAsync(connection, transaction, id, ct, forPublication: true))
            return ItineraryWriteResult.DuplicateItinerary;

        await using var confirm = new NpgsqlCommand("""
            UPDATE fyi.itinerary
            SET status = @confirmed, updated_by = @editor, updated_at = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            WHERE id = @id
            """, connection, transaction);
        confirm.Parameters.AddWithValue("id", id);
        confirm.Parameters.AddWithValue("editor", editor);
        confirm.Parameters.AddWithValue("confirmed", Confirmed);
        await confirm.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return ItineraryWriteResult.Saved;
    }

    /// <inheritdoc />
    public async Task<bool> UpdateParticipationAsync(
        Guid editor, Guid id, bool accepts, CancellationToken ct)
    {
        await using var update = dataSource.CreateCommand("""
            UPDATE fyi.itinerary
            SET accepts_economic_stops = @accepts,
                updated_by = @editor, updated_at = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            WHERE id = @id AND created_by = @editor AND status = @confirmed
              AND (NOT @accepts OR (SELECT count(DISTINCT stop_id)
                  FROM fyi.itinerary_stops WHERE itinerary_id = @id) >= 2)
            """);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("editor", editor);
        update.Parameters.AddWithValue("confirmed", Confirmed);
        update.Parameters.AddWithValue("accepts", accepts);
        return await update.ExecuteNonQueryAsync(ct) == 1;
    }

    private static async Task<bool> LockFixedStopsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid itineraryId, Guid[] stopIds,
        CancellationToken ct, Guid? sourceId = null)
    {
        if (stopIds.Length == 0) return true;
        // Keep eligible catalog, target and source stops in place until the transaction commits.
        await using var command = new NpgsqlCommand($"""
            SELECT count(*) FROM (
                SELECT s.id FROM fyi.stop s
                WHERE s.id = ANY(@stops) AND ({ValidFixedStop})
                  AND (draft_itinerary_id IS NULL OR draft_itinerary_id = @id
                       OR (draft_itinerary_id = @source AND EXISTS (
                           SELECT 1 FROM fyi.itinerary_stops links
                           WHERE links.itinerary_id = @source AND links.stop_id = s.id
                       )))
                ORDER BY id FOR SHARE
            ) AS selected
            """, connection, transaction);
        command.Parameters.AddWithValue("stops", stopIds);
        command.Parameters.AddWithValue("id", itineraryId);
        command.Parameters.AddWithValue("source", NpgsqlDbType.Uuid, (object?)sourceId ?? DBNull.Value);
        command.Parameters.AddWithValue("accepted", Accepted);
        return (long)(await command.ExecuteScalarAsync(ct))! == stopIds.Length;
    }

    private static async Task<bool> HasDistinctStopsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid[] stopIds, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"""
            SELECT count(DISTINCT ({StopIdentity}))
            FROM fyi.stop s WHERE s.id = ANY(@stops)
            """, connection, transaction);
        command.Parameters.AddWithValue("stops", stopIds);
        return (long)(await command.ExecuteScalarAsync(ct))! == stopIds.Length;
    }

    /// <summary>Checks whether the itinerary already exists with the same title and visit order.</summary>
    private static async Task<bool> HasDuplicateItineraryAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, CancellationToken ct,
        bool forPublication = false)
    {
        // The automatic suffix distinguishes drafts. Publication compares their titles without it.
        var titleKey = forPublication
            ? "regexp_replace(btrim(title), '([[:space:]]+[(]copia( [0-9]+)?[)])+$', '', 'i')"
            : "title";
        // Serialize equivalent writes so the comparison sees any itinerary committed while waiting.
        await using var titleLock = new NpgsqlCommand($"""
            SELECT pg_advisory_xact_lock(hashtextextended({titleKey}, 0))
            FROM fyi.itinerary WHERE id = @id
            """, connection, transaction);
        titleLock.Parameters.AddWithValue("id", id);
        await titleLock.ExecuteNonQueryAsync(ct);

        await using var check = new NpgsqlCommand($"""
            WITH stop_orders AS (
                SELECT i.id, jsonb_agg(jsonb_build_array({StopIdentity})
                                      ORDER BY links."order", links.id) AS visits
                FROM fyi.itinerary i
                JOIN fyi.itinerary_stops links ON links.itinerary_id = i.id
                JOIN fyi.stop s ON s.id = links.stop_id
                WHERE {titleKey} = (SELECT {titleKey} FROM fyi.itinerary WHERE id = @id)
                  AND (i.id = @id OR NOT @forPublication OR i.status = @confirmed)
                GROUP BY i.id
            )
            SELECT EXISTS (
                SELECT 1 FROM stop_orders submitted
                JOIN stop_orders existing ON existing.visits = submitted.visits
                WHERE submitted.id = @id AND existing.id <> @id
            )
            """, connection, transaction);
        check.Parameters.AddWithValue("id", id);
        check.Parameters.AddWithValue("forPublication", forPublication);
        check.Parameters.AddWithValue("confirmed", Confirmed);
        return (bool)(await check.ExecuteScalarAsync(ct))!;
    }

    private static async Task<Guid[]> ReadStopOrderAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT array_agg(stop_id ORDER BY "order", id) FROM fyi.itinerary_stops WHERE itinerary_id = @id
            """, connection, transaction);
        command.Parameters.AddWithValue("id", id);
        return await command.ExecuteScalarAsync(ct) as Guid[] ?? [];
    }

    private static bool HasDuplicateStopIds(IEnumerable<DraftStopChange> stops)
    {
        var ids = new HashSet<Guid>();
        return stops.Any(stop => stop.StopId is Guid id && !ids.Add(id));
    }

    private static Stop ReadStop(NpgsqlDataReader reader, int offset) => new()
    {
        Id = reader.GetGuid(offset),
        Name = reader.GetString(offset + 1),
        Description = reader.GetString(offset + 2),
        Latitude = reader.GetDecimal(offset + 3),
        Longitude = reader.GetDecimal(offset + 4),
        Municipality = ReadText(reader, offset + 5),
        Province = ReadText(reader, offset + 6),
        SourceUrl = ReadText(reader, offset + 7),
        Status = reader.GetString(offset + 8),
        IsFixed = reader.GetBoolean(offset + 9),
        NumericCap = reader.GetDecimal(offset + 10),
        Price = reader.GetDecimal(offset + 11),
        ProposedBy = ReadNullable<Guid>(reader, offset + 12),
        CreatedAt = ReadNullable<DateTime>(reader, offset + 13),
        UpdatedAt = ReadNullable<DateTime>(reader, offset + 14),
        ApprovedBy = ReadNullable<Guid>(reader, offset + 15),
        ApprovedAt = ReadNullable<DateTime>(reader, offset + 16),
        CoverImageUrl = ReadText(reader, offset + 17)
    };

    private static string? ReadText(NpgsqlDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetString(column);

    private static T? ReadNullable<T>(NpgsqlDataReader reader, int column) where T : struct =>
        reader.IsDBNull(column) ? null : reader.GetFieldValue<T>(column);

    private static void AddEditorScope(NpgsqlCommand command, Guid? editor)
    {
        command.Parameters.AddWithValue("editor", NpgsqlDbType.Uuid, (object?)editor ?? DBNull.Value);
        command.Parameters.AddWithValue("pending", Pending);
    }

    private const string ItineraryFieldsAssignment = "title = @title, theme = @theme, description = @description, geographic_area = @area,";

    private static void AddItineraryFields(NpgsqlCommand command, ItineraryFields fields)
    {
        command.Parameters.AddWithValue("title", fields.Title);
        command.Parameters.AddWithValue("theme", fields.Theme.Label());
        command.Parameters.AddWithValue("description", fields.Description);
        command.Parameters.AddWithValue("area", fields.GeographicArea);
    }

    private static ItineraryStatus ReadItineraryStatus(NpgsqlDataReader reader, int column) =>
        Enum.Parse<ItineraryStatus>(reader.GetString(column), ignoreCase: true);

    private static string ToDatabaseStatus(ItineraryStatus status) => status.ToString().ToLowerInvariant();
}

/// <summary>Outcomes the itinerary store returns for the controller to translate into HTTP responses.</summary>
public enum ItineraryWriteResult
{
    /// <summary>The operation succeeded.</summary>
    Saved,
    /// <summary>Another itinerary has the same title and ordered stops.</summary>
    DuplicateItinerary,
    /// <summary>The itinerary is absent or outside the operation's owner and state scope.</summary>
    NotFound,
    /// <summary>One or more selected stops are missing or ineligible for the itinerary.</summary>
    UnavailableStops,
    /// <summary>The selection repeats IDs or equivalent stop details.</summary>
    DuplicateStops,
    /// <summary>The itinerary lacks enough distinct stops or the editorial fields required to publish.</summary>
    IncompleteItinerary,
    /// <summary>The revision targets an itinerary outside the confirmed state.</summary>
    NotPublished,
    /// <summary>The revision is empty or tries to replace the details of an existing stop inline.</summary>
    InvalidRevision,
    /// <summary>Another database record prevents the itinerary or its private stops from being deleted.</summary>
    HasDependencies
}
