using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;
using NpgsqlTypes;
using static FYI.Managers.Database.CatalogService;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>Changes only the metadata and ownership-scoped rows of the locked itinerary.</summary>
internal sealed class ItineraryWrite(NpgsqlTransaction transaction, Guid editor, Guid id)
{
    internal async Task InsertAsync(ItineraryFields fields, bool acceptsEconomicStops, CancellationToken ct)
    {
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
    }

    internal async Task<bool> LockSourceAsync(Guid originalId, CancellationToken ct)
    {
        // The private stops of the source must remain available until the copy is complete.
        await using var source = transaction.Command($"""
            SELECT 1 FROM fyi.itinerary i WHERE i.id = @id AND {VisibleItinerary} FOR SHARE
            """);
        source.Parameters.AddWithValue("id", originalId);
        AddEditorScope(source, editor);
        return await source.ExecuteScalarAsync(ct) is not null;
    }

    /// <summary>Metadata captured under the owner lock for revision and publication checks.</summary>
    internal sealed record StoredItinerary(string Status, string Title, ItineraryTheme? Theme,
        string Description, string? Area, bool AcceptsEconomicStops)
    {
        // The publication check uses the same space trimming as PostgreSQL btrim on legacy metadata.
        internal bool HasPublicationFields =>
            Theme is not null && Title.Trim(' ').Length > 0 && Description.Trim(' ').Length > 0;

        internal bool Matches(ItineraryFields fields) =>
            Title == fields.Title && Theme == fields.Theme && Description == fields.Description &&
            Area == fields.GeographicArea;
    }

    internal async Task<StoredItinerary?> LockAsync(CancellationToken ct)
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

    // Only a published revision can change the status here. All private edits retain their state.
    internal async Task<bool> UpdateAsync(ItineraryFields? fields, bool? acceptsEconomicStops,
        string currentStatus, string? revisedStatus, CancellationToken ct)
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
        update.Parameters.AddWithValue("currentStatus", currentStatus);
        update.AddNullable("accepts", NpgsqlDbType.Boolean, acceptsEconomicStops);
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
