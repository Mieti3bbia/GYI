using System.Data;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;
using static FYI.Managers.Database.ItinerarySql;
using static FYI.Managers.Database.Postgres;
using static FYI.Managers.Database.StopRows;

namespace FYI.Managers.Database;

/// <summary>Reads catalog and route data and owns the transaction boundary for each editorial operation.</summary>
public sealed class PostgresDBService(NpgsqlDataSource dataSource) : IItineraryStore
{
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
            stops.Add(ReadStop(reader));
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
        AddVisibility(command, editor);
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
        AddVisibility(command, editor);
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
        var result = await WriteAsync(editor, id,
            write => write.CreateAsync(fields, stops, acceptsEconomicStops, sourceId, ct), ct);
        return (result, result == ItineraryWriteResult.Saved ? id : Guid.Empty);
    }

    /// <inheritdoc />
    public async Task<ItineraryWriteResult> UpdateDraftAsync(Guid editor, Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct)
    {
        if (HasDuplicateStopIds(stops)) return ItineraryWriteResult.DuplicateStops;
        return await WriteAsync(editor, id, write => write.UpdateDraftAsync(stops, fields, acceptsEconomicStops, ct), ct);
    }

    /// <inheritdoc />
    public async Task<ItineraryWriteResult> ProposeRevisionAsync(Guid editor, Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct)
    {
        if (HasDuplicateStopIds(stops)) return ItineraryWriteResult.DuplicateStops;
        return await WriteAsync(editor, id, write => write.ReviseAsync(stops, fields, acceptsEconomicStops, ct), ct);
    }

    /// <inheritdoc />
    public Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid editor, Guid id, CancellationToken ct) =>
        WriteAsync(editor, id, write => write.ConfirmAsync(ct), ct);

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

    /// <inheritdoc />
    public async Task<ItineraryWriteResult> DeleteItineraryAsync(Guid editor, Guid id, CancellationToken ct)
    {
        try
        {
            return await WriteAsync(editor, id, write => write.DeleteAsync(ct), ct);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return ItineraryWriteResult.HasDependencies;
        }
    }

    /// <summary>
    /// Each operation owns one connection. Returning a failed outcome disposes the transaction without
    /// committing any intermediate metadata, stops or database trigger effects.
    /// </summary>
    private async Task<ItineraryWriteResult> WriteAsync(Guid editor, Guid id,
        Func<ItineraryWrite, Task<ItineraryWriteResult>> change, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        // Duplicate checks must see committed writes after waiting for the title lock.
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var result = await change(new ItineraryWrite(transaction, editor, id));
        if (result == ItineraryWriteResult.Saved) await transaction.CommitAsync(ct);
        return result;
    }

    private static bool HasDuplicateStopIds(IEnumerable<DraftStopChange> stops)
    {
        var ids = new HashSet<Guid>();
        return stops.Any(stop => stop.StopId is Guid id && !ids.Add(id));
    }
}
