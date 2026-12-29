using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;
using NpgsqlTypes;
using static FYI.Managers.Database.Postgres;
using static FYI.Managers.Database.StopRows;

namespace FYI.Managers.Database;

/// <summary>Visibility rules shared by the public catalog, editor details and source selection for a copy.</summary>
internal static class CatalogService
{
    internal const string Pending = "pending";
    internal const string Confirmed = "confirmed";
    internal const string Withdrawn = "withdrawn";
    internal const string Published = $"i.status = '{Confirmed}'";

    // A null editor is the public scope. Withdrawn routes remain visible to the owner only.
    internal const string VisibleItinerary = $"""
        (({Published} AND @editor IS NULL)
         OR (i.created_by = @editor AND i.status IN ('{Pending}', '{Confirmed}', '{Withdrawn}')))
        """;

    internal static void AddEditorScope(NpgsqlCommand command, Guid? editor) =>
        command.AddNullable("editor", NpgsqlDbType.Uuid, editor);

    internal static ItineraryStatus ReadItineraryStatus(NpgsqlDataReader reader, int column) =>
        Enum.Parse<ItineraryStatus>(reader.GetString(column), ignoreCase: true);

    /// <summary>Applies visibility and filters before projecting the catalog preview.</summary>
    internal static async Task<IReadOnlyList<ItineraryListing>> ListAsync(NpgsqlDataSource dataSource,
        Guid? editor, string? query, string? theme, CancellationToken ct)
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

    /// <summary>
    /// Record the actor and instant returned by the guarded update. History, visibility,
    /// participation and any opening notifications commit together.
    /// </summary>
    internal static async Task<ItineraryWriteResult> ChangePublicationAsync(NpgsqlTransaction transaction,
        Guid editor, Guid id, string previous, string status, bool accepts, CancellationToken ct)
    {
        await using var command = transaction.Command("""
            WITH changed AS (
                UPDATE fyi.itinerary
                SET status = @status, accepts_economic_stops = @accepts,
                    updated_by = @editor, updated_at = clock_timestamp() AT TIME ZONE 'UTC'
                WHERE id = @id AND created_by = @editor AND status = @previous
                RETURNING id, status, updated_by, updated_at
            )
            INSERT INTO fyi.itinerary_publication_history
                (itinerary_id, previous_status, status, editor_id, decided_at)
            SELECT id, @previous, status, updated_by, updated_at AT TIME ZONE 'UTC' FROM changed
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("editor", editor);
        command.Parameters.AddWithValue("previous", previous);
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("accepts", accepts);
        return await command.ExecuteNonQueryAsync(ct) == 1
            ? ItineraryWriteResult.Saved
            : ItineraryWriteResult.NotFound;
    }

    // A second result set avoids multiplying every stop by every previous decision.
    private const string EditorHistory = """
        SELECT h.previous_status, h.status, concat_ws(' ', u.firstname, u.lastname), h.decided_at
        FROM fyi.itinerary_publication_history h
        JOIN fyi.itinerary i ON i.id = h.itinerary_id
        JOIN fyi.users u ON u.id = h.editor_id
        WHERE i.id = @id AND i.created_by = @editor
        ORDER BY h.id DESC;
        """;

    /// <summary>Reads the same ordered route for the catalog and a consistent shared summary snapshot.</summary>
    internal static async Task<Itinerary?> ReadDetailAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        Guid? editor, Guid id, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand($"""
            SELECT i.title, i.theme, i.description, i.geographic_area, i.is_customizable, i.created_at,
                   i.updated_by, i.updated_at, i.status, i.created_by,
                   i.accepts_economic_stops, {StopColumns}
            FROM fyi.itinerary i
            LEFT JOIN fyi.itinerary_stops links ON links.itinerary_id = i.id
            LEFT JOIN fyi.stop s ON s.id = links.stop_id
            WHERE i.id = @id AND {VisibleItinerary}
            ORDER BY links."order", links.id;
            {(editor.HasValue ? EditorHistory : "")}
            SELECT departure_stop_id, arrival_stop_id FROM fyi.segment_ranking
            WHERE itinerary_id = @id AND enabled;
            {PackageRows.ForItinerary}
            """, connection, transaction);
        AddEditorScope(command, editor);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        var itinerary = ReadHeader(reader, id);
        await ReadStopsAsync(reader, itinerary, ct);
        if (editor.HasValue && await reader.NextResultAsync(ct))
            await ReadHistoryAsync(reader, itinerary, ct);
        if (await reader.NextResultAsync(ct))
            await ReadRankedSegmentsAsync(reader, itinerary, ct);
        if (await reader.NextResultAsync(ct))
            itinerary.Packages = await PackageRows.ReadAsync(reader, ct);
        return itinerary;
    }

    private static Itinerary ReadHeader(NpgsqlDataReader reader, Guid id) => new()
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

    // The first row contains the header even for an itinerary with no stops.
    private static async Task ReadStopsAsync(NpgsqlDataReader reader, Itinerary itinerary, CancellationToken ct)
    {
        const int stopColumn = 11;
        do
        {
            if (!reader.IsDBNull(stopColumn)) itinerary.Stops.Add(ReadStop(reader, stopColumn));
        } while (await reader.ReadAsync(ct));
    }

    private static async Task ReadHistoryAsync(NpgsqlDataReader reader, Itinerary itinerary, CancellationToken ct)
    {
        while (await reader.ReadAsync(ct))
            itinerary.PublicationHistory.Add(new(ReadItineraryStatus(reader, 0), ReadItineraryStatus(reader, 1),
                reader.GetString(2), reader.GetDateTime(3)));
    }

    private static async Task ReadRankedSegmentsAsync(NpgsqlDataReader reader, Itinerary itinerary, CancellationToken ct)
    {
        while (await reader.ReadAsync(ct))
            itinerary.RankedSegments.Add((reader.GetGuid(0), reader.GetGuid(1)));
    }
}
