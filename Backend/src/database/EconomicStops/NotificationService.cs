using System.Globalization;
using GYI.src.dataModels;
using Npgsql;
using static FYI.Managers.Database.Postgres;

namespace FYI.Managers.Database;

/// <summary>Operator subscriptions, opening notices and delivery of moderation decisions.</summary>
internal sealed class NotificationService(NpgsqlDataSource dataSource)
{
    /// <summary>
    /// Copy the reviewed row while the transaction holds its lock. A later revision must not
    /// change the segment, name or reason already delivered to the operator.
    /// </summary>
    internal static async Task NotifyDecisionAsync(NpgsqlTransaction transaction, Guid proposalId, CancellationToken ct)
    {
        await using var notify = transaction.Command("""
            INSERT INTO fyi.itinerary_notification
                (operator_id, itinerary_id, proposal_id, proposal_revision, outcome,
                 proposal_name, departure_name, arrival_name, rejection_reason, matching_caps)
            SELECT operator_id, itinerary_id, id, revision, status,
                   name, departure_name, arrival_name, rejection_reason, ARRAY[]::integer[]
            FROM fyi.economic_stop_proposal WHERE id = @proposal
            ON CONFLICT (proposal_id, proposal_revision) WHERE proposal_id IS NOT NULL DO NOTHING
            """);
        notify.Parameters.AddWithValue("proposal", proposalId);
        await notify.ExecuteNonQueryAsync(ct);
    }

    internal static async Task NotifyPackageDecisionAsync(NpgsqlTransaction transaction, Guid packageId, int revision,
        CancellationToken ct)
    {
        await using var notify = transaction.Command("""
            INSERT INTO fyi.itinerary_notification
                (operator_id, itinerary_id, package_version_id, outcome, proposal_name,
                 departure_name, arrival_name, rejection_reason, matching_caps)
            SELECT operator_id, itinerary_id, id, status, name, departure_name, arrival_name,
                   rejection_reason, ARRAY[]::integer[]
            FROM fyi.experience_package WHERE package_id = @package AND revision = @revision
            """);
        notify.Parameters.AddWithValue("package", packageId);
        notify.Parameters.AddWithValue("revision", revision);
        await notify.ExecuteNonQueryAsync(ct);
    }

    internal async Task SetActivityAreaAsync(Guid actor, ActivityArea? area, CancellationToken ct)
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
        if (area is not null) ItineraryService.BindArea(command, area);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal async Task<OperatorInbox> GetInboxAsync(Guid actor, CancellationToken ct)
    {
        // Read settings, CAPs and notifications in one round trip. A missing area is independent of CAPs.
        await using var command = dataSource.CreateCommand("""
            SELECT u.notifications_enabled, a.latitude, a.longitude, a.radius_km
            FROM fyi.users u LEFT JOIN fyi.economic_operator_area a ON a.operator_id = u.id
            WHERE u.id = @actor;
            SELECT cap FROM fyi.economic_operator_cap WHERE operator_id = @actor ORDER BY cap;
            SELECT n.id, n.itinerary_id, i.title, n.matching_caps, n.created_at, n.read_at IS NOT NULL,
                   EXISTS (SELECT 1 FROM fyi.open_segments s WHERE s.itinerary_id = i.id),
                   n.proposal_name, n.rejection_reason, n.proposal_id, n.outcome, n.departure_name, n.arrival_name,
                   n.matched_area, b.package_id, b.revision
            FROM fyi.itinerary_notification n
            JOIN fyi.itinerary i ON i.id = n.itinerary_id
            LEFT JOIN fyi.experience_package b ON b.id = n.package_version_id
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
            ReadText(reader, 12), reader.GetBoolean(13), ReadNullable<Guid>(reader, 14), ReadNullable<int>(reader, 15));

    internal async Task SetActivityCapAsync(Guid actor, int cap, bool active, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(active
            ? "INSERT INTO fyi.economic_operator_cap (operator_id, cap) VALUES (@actor, @cap) ON CONFLICT DO NOTHING"
            : "DELETE FROM fyi.economic_operator_cap WHERE operator_id = @actor AND cap = @cap");
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("cap", cap);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal async Task<bool> ReadNotificationAsync(Guid actor, Guid id, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            UPDATE fyi.itinerary_notification SET read_at = coalesce(read_at, now())
            WHERE id = @id AND operator_id = @actor
            """);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("id", id);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    internal async Task<bool> SetNotificationsEnabledAsync(Guid actor, bool enabled, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("UPDATE fyi.users SET notifications_enabled = @enabled WHERE id = @actor");
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("enabled", enabled);
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }

    private static string FormatCap(int cap) => cap.ToString("D5", CultureInfo.InvariantCulture);
}
