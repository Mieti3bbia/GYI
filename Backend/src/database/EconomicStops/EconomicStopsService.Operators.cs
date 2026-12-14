using System.Globalization;
using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>Opportunity discovery, operator activity preferences and notification delivery state.</summary>
public sealed partial class EconomicStopsService
{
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
    public async Task<OperatorInbox> GetInboxAsync(Guid actor, CancellationToken ct)
    {
        // Read settings, CAPs and notifications in one round trip. A missing area is independent of CAPs.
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
            notifications.Add(ReadNotification(reader));
        return new(caps, notifications, notificationsEnabled, area);
    }

    private static ItineraryNotification ReadNotification(NpgsqlDataReader reader) =>
        new(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2),
            reader.GetFieldValue<int[]>(3).Select(FormatCap).ToArray(), reader.GetDateTime(4),
            reader.GetBoolean(5), reader.GetBoolean(6), ReadText(reader, 7), ReadText(reader, 8),
            ReadNullable<Guid>(reader, 9), ReadText(reader, 10), ReadText(reader, 11),
            ReadText(reader, 12), reader.GetBoolean(13));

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

    private static string FormatCap(int cap) => cap.ToString("D5", CultureInfo.InvariantCulture);
}
