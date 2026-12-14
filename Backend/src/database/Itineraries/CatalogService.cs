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
    internal const string Published = $"i.status = '{Confirmed}'";

    // A null editor is the public scope. An authenticated editor sees only their own drafts and publications.
    internal const string VisibleItinerary = $"""
        (({Published} AND @editor IS NULL)
         OR (i.created_by = @editor AND i.status IN ('{Pending}', '{Confirmed}')))
        """;

    internal static void AddEditorScope(NpgsqlCommand command, Guid? editor) =>
        command.Parameters.AddWithValue("editor", NpgsqlDbType.Uuid, (object?)editor ?? DBNull.Value);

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
    /// The catalog reads publication status directly. This one update also fires the opening
    /// notification trigger when participation was requested on the draft.
    /// </summary>
    internal static async Task<ItineraryWriteResult> PublishAsync(NpgsqlTransaction transaction,
        Guid editor, Guid id, CancellationToken ct)
    {
        await using var confirm = transaction.Command("""
            UPDATE fyi.itinerary
            SET status = @confirmed, updated_by = @editor, updated_at = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            WHERE id = @id AND created_by = @editor AND status = @pending
            """);
        confirm.Parameters.AddWithValue("id", id);
        confirm.Parameters.AddWithValue("editor", editor);
        confirm.Parameters.AddWithValue("confirmed", Confirmed);
        confirm.Parameters.AddWithValue("pending", Pending);
        return await confirm.ExecuteNonQueryAsync(ct) == 1
            ? ItineraryWriteResult.Saved
            : ItineraryWriteResult.NotFound;
    }

    /// <summary>Reads the same ordered route for the catalog and a consistent shared summary snapshot.</summary>
    internal static async Task<Itinerary?> ReadDetailAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        Guid? editor, Guid id, CancellationToken ct)
    {
        const int stopColumn = 11;
        await using var command = new NpgsqlCommand($"""
            SELECT i.title, i.theme, i.description, i.geographic_area, i.is_customizable, i.created_at,
                   i.updated_by, i.updated_at, i.status, i.created_by,
                   i.accepts_economic_stops, {StopColumns}
            FROM fyi.itinerary i
            LEFT JOIN fyi.itinerary_stops links ON links.itinerary_id = i.id
            LEFT JOIN fyi.stop s ON s.id = links.stop_id
            WHERE i.id = @id AND {VisibleItinerary}
            ORDER BY links."order", links.id
            """, connection, transaction);
        AddEditorScope(command, editor);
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
}
