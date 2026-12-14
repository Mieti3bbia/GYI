using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Participation is checked under a row lock, with absent and foreign itineraries treated alike.</summary>
internal enum Participation { NotFound, Closed, Open }

/// <summary>Operator discovery and participation checks use the publication and segment data of the itinerary.</summary>
internal sealed partial class ItineraryService
{
    internal static async Task<IReadOnlyList<OpenItinerary>> GetOpenItinerariesAsync(NpgsqlDataSource dataSource,
        CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT DISTINCT itinerary_id, title FROM fyi.open_segments ORDER BY title, itinerary_id
            """);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var itineraries = new List<OpenItinerary>();
        while (await reader.ReadAsync(ct)) itineraries.Add(new(reader.GetGuid(0), reader.GetString(1)));
        return itineraries;
    }

    internal static async Task<IReadOnlyList<Opportunity>> FindOpportunitiesAsync(NpgsqlDataSource dataSource,
        ActivityArea area, CancellationToken ct)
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
        // The SQL order keeps each itinerary contiguous and its matching segments in visit order.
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

    internal static void BindArea(NpgsqlCommand command, ActivityArea area)
    {
        command.Parameters.AddWithValue("lat", area.Latitude);
        command.Parameters.AddWithValue("lon", area.Longitude);
        command.Parameters.AddWithValue("radius", area.RadiusKm);
    }

    // Opening participation and delivering notices to matching operators share the same SQL statement.
    internal static async Task<bool> UpdateParticipationAsync(NpgsqlDataSource dataSource,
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
        update.Parameters.AddWithValue("confirmed", CatalogService.Confirmed);
        update.Parameters.AddWithValue("accepts", accepts);
        return await update.ExecuteNonQueryAsync(ct) == 1;
    }

    /// <summary>A closed itinerary still allows edits and rejection of existing proposals.</summary>
    internal static async Task<Participation> LockParticipationAsync(NpgsqlTransaction transaction, Guid itineraryId,
        Guid? editor, CancellationToken ct)
    {
        await using var command = transaction.Command($"""
            SELECT {CatalogService.Published} AND i.accepts_economic_stops
            FROM fyi.itinerary i
            WHERE i.id = @id AND (@editor IS NULL OR i.created_by = @editor) FOR UPDATE
            """);
        command.Parameters.AddWithValue("id", itineraryId);
        CatalogService.AddEditorScope(command, editor);
        return await command.ExecuteScalarAsync(ct) switch
        {
            true => Participation.Open,
            false => Participation.Closed,
            _ => Participation.NotFound
        };
    }
}
