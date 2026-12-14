using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;
using NpgsqlTypes;
using static FYI.Managers.Database.ItinerarySql;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>
/// One editor's change to a single itinerary. The store commits only a Saved outcome. SQL that
/// changes links or compares visit orders is kept in ItineraryRoute under this same transaction.
/// </summary>
internal sealed class ItineraryWrite(NpgsqlTransaction transaction, Guid editor, Guid id)
{
    private readonly ItineraryRoute route = new(transaction, editor, id);

    internal async Task<ItineraryWriteResult> CreateAsync(ItineraryFields fields, DraftStopChange[] stops,
        bool acceptsEconomicStops, Guid? sourceId, CancellationToken ct)
    {
        if (sourceId is Guid originalId && !await LockSourceAsync(originalId, ct))
            return ItineraryWriteResult.NotFound;

        await using var command = transaction.Command("""
            INSERT INTO fyi.itinerary
                (id, title, theme, description, geographic_area, status, is_customizable,
                 accepts_economic_stops, created_by, created_at)
            VALUES (@id, @title, @theme, @description, @area, @pending, false, @accepts, @editor,
                    CURRENT_TIMESTAMP AT TIME ZONE 'UTC')
            """);
        command.Parameters.AddWithValue("id", id);
        AddItineraryFields(command, fields);
        command.Parameters.AddWithValue("accepts", acceptsEconomicStops);
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("pending", Pending);
        await command.ExecuteNonQueryAsync(ct);

        return await SaveDraftRouteAsync(stops, sourceId, ct);
    }

    private async Task<bool> LockSourceAsync(Guid originalId, CancellationToken ct)
    {
        // The private stops of the source must remain available until the copy is complete.
        await using var source = transaction.Command($"""
            SELECT 1 FROM fyi.itinerary i WHERE i.id = @id AND {VisibleItinerary} FOR SHARE
            """);
        source.Parameters.AddWithValue("id", originalId);
        AddVisibility(source, editor);
        return await source.ExecuteScalarAsync(ct) is not null;
    }

    internal async Task<ItineraryWriteResult> UpdateDraftAsync(DraftStopChange[] stops, ItineraryFields? fields,
        bool? acceptsEconomicStops, CancellationToken ct)
    {
        // The conditional update obtains the itinerary lock before any stop links can change.
        if (!await UpdateAsync(fields, acceptsEconomicStops, revisedStatus: null, ct))
            return ItineraryWriteResult.NotFound;

        return await SaveDraftRouteAsync(stops, sourceId: null, ct);
    }

    private async Task<ItineraryWriteResult> SaveDraftRouteAsync(DraftStopChange[] stops, Guid? sourceId,
        CancellationToken ct)
    {
        var result = await route.ReplaceAsync(stops, ct, sourceId);
        return result == ItineraryWriteResult.Saved ? await route.CheckDuplicateAsync(ct) : result;
    }

    internal async Task<ItineraryWriteResult> ReviseAsync(DraftStopChange[] stops, ItineraryFields? fields,
        bool? acceptsEconomicStops, CancellationToken ct)
    {
        var current = await LockRevisionAsync(ct);
        if (current is null) return ItineraryWriteResult.NotFound;
        if (current.Status != Confirmed) return ItineraryWriteResult.NotPublished;

        // A published revision can link new stops but cannot edit an existing stop in place.
        if (stops.Any(stop => stop.StopId.HasValue && stop.Details is not null))
            return ItineraryWriteResult.InvalidRevision;

        var originalOrder = await route.ReadOrderAsync(ct);
        var routeChanged = !stops.Select(s => s.StopId).SequenceEqual(originalOrder.Select(stopId => (Guid?)stopId));
        var fieldsChanged = fields is not null && !current.Matches(fields);
        var requiresConfirmation = routeChanged || fieldsChanged;
        if (!requiresConfirmation && acceptsEconomicStops is null)
            return ItineraryWriteResult.InvalidRevision;

        if (routeChanged)
        {
            var result = await route.ReplaceAsync(stops, ct);
            if (result != ItineraryWriteResult.Saved) return result;
        }

        // A participation-only operation stays public. A new route closes participation unless the
        // editor explicitly selects a preference for its next publication.
        var accepts = acceptsEconomicStops ?? (!routeChanged && current.AcceptsEconomicStops);
        var status = requiresConfirmation ? Pending : Confirmed;
        if (!await UpdateAsync(fieldsChanged ? fields : null, accepts, status, ct))
            return ItineraryWriteResult.NotFound;

        return requiresConfirmation ? await route.CheckDuplicateAsync(ct) : ItineraryWriteResult.Saved;
    }

    private sealed record StoredItinerary(string Status, string Title, ItineraryTheme? Theme,
        string Description, string? Area, bool AcceptsEconomicStops)
    {
        internal bool Matches(ItineraryFields fields) =>
            Title == fields.Title && Theme == fields.Theme && Description == fields.Description &&
            Area == fields.GeographicArea;
    }

    private async Task<StoredItinerary?> LockRevisionAsync(CancellationToken ct)
    {
        await using var itinerary = transaction.Command("""
            SELECT status, title, theme, description, geographic_area, accepts_economic_stops
            FROM fyi.itinerary WHERE id = @id AND created_by = @editor FOR UPDATE
            """);
        itinerary.Parameters.AddWithValue("id", id);
        itinerary.Parameters.AddWithValue("editor", editor);
        await using var reader = await itinerary.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        return new(reader.GetString(0), reader.GetString(1), ItineraryThemes.Parse(ReadText(reader, 2)),
            reader.GetString(3), ReadText(reader, 4), reader.GetBoolean(5));
    }

    internal async Task<ItineraryWriteResult> ConfirmAsync(CancellationToken ct)
    {
        await using var draft = transaction.Command("""
            SELECT status, btrim(title) <> '' AND theme IS NOT NULL AND btrim(description) <> ''
            FROM fyi.itinerary
            WHERE id = @id AND created_by = @editor AND status IN (@pending, @confirmed)
            FOR UPDATE
            """);
        AddVisibility(draft, editor);
        draft.Parameters.AddWithValue("id", id);
        await using (var reader = await draft.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return ItineraryWriteResult.NotFound;
            if (ReadItineraryStatus(reader, 0) == ItineraryStatus.Confirmed) return ItineraryWriteResult.Saved;
            if (!reader.GetBoolean(1)) return ItineraryWriteResult.IncompleteItinerary;
        }

        var result = await route.ValidateForPublicationAsync(ct);
        if (result != ItineraryWriteResult.Saved) return result;

        await using var confirm = transaction.Command("""
            UPDATE fyi.itinerary
            SET status = @confirmed, updated_by = @editor, updated_at = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            WHERE id = @id
            """);
        confirm.Parameters.AddWithValue("id", id);
        confirm.Parameters.AddWithValue("editor", editor);
        confirm.Parameters.AddWithValue("confirmed", Confirmed);
        await confirm.ExecuteNonQueryAsync(ct);
        return ItineraryWriteResult.Saved;
    }

    internal async Task<ItineraryWriteResult> DeleteAsync(CancellationToken ct)
    {
        await using var itinerary = transaction.Command("""
            SELECT 1 FROM fyi.itinerary WHERE id = @id AND created_by = @editor FOR UPDATE
            """);
        itinerary.Parameters.AddWithValue("id", id);
        itinerary.Parameters.AddWithValue("editor", editor);
        if (await itinerary.ExecuteScalarAsync(ct) is null) return ItineraryWriteResult.NotFound;

        await using var delete = transaction.Command("""
            DELETE FROM fyi.itinerary_stops WHERE itinerary_id = @id;
            DELETE FROM fyi.stop WHERE draft_itinerary_id = @id;
            DELETE FROM fyi.itinerary WHERE id = @id;
            """);
        delete.Parameters.AddWithValue("id", id);
        await delete.ExecuteNonQueryAsync(ct);
        return ItineraryWriteResult.Saved;
    }

    // Only a published revision can change the status here. A draft update retains its state.
    private async Task<bool> UpdateAsync(ItineraryFields? fields, bool? acceptsEconomicStops,
        string? revisedStatus, CancellationToken ct)
    {
        var statusAssignment = revisedStatus is null ? "" : "status = @revisedStatus,";
        await using var update = transaction.Command($"""
            UPDATE fyi.itinerary
            SET {(fields is null ? "" : ItineraryFieldsAssignment)} {statusAssignment}
                accepts_economic_stops = coalesce(@accepts, accepts_economic_stops),
                updated_by = @editor, updated_at = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            WHERE id = @id AND created_by = @editor AND status = @currentStatus
            """);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("editor", editor);
        update.Parameters.AddWithValue("currentStatus", revisedStatus is null ? Pending : Confirmed);
        update.Parameters.AddWithValue("accepts", NpgsqlDbType.Boolean, (object?)acceptsEconomicStops ?? DBNull.Value);
        if (revisedStatus is not null) update.Parameters.AddWithValue("revisedStatus", revisedStatus);
        if (fields is not null) AddItineraryFields(update, fields);
        return await update.ExecuteNonQueryAsync(ct) == 1;
    }

    private const string ItineraryFieldsAssignment = "title = @title, theme = @theme, description = @description, geographic_area = @area,";

    private static void AddItineraryFields(NpgsqlCommand command, ItineraryFields fields)
    {
        command.Parameters.AddWithValue("title", fields.Title);
        command.Parameters.AddWithValue("theme", fields.Theme.Label());
        command.Parameters.AddWithValue("description", fields.Description);
        command.Parameters.AddWithValue("area", fields.GeographicArea);
    }
}
