using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Package statements share the transaction that locked participation and the member proposals.</summary>
internal sealed class PackageWrite(NpgsqlTransaction tx)
{
    internal async Task<Guid?> FindRouteAsync(Guid actor, Guid? id, Guid firstProposal, CancellationToken ct)
    {
        // Derive the itinerary from an owned record. An edit cannot move an offer to someone else's route.
        await using var lookup = tx.Command(id.HasValue
            ? """
              SELECT itinerary_id FROM fyi.experience_package
              WHERE package_id = @id AND operator_id = @actor AND deleted_at IS NULL LIMIT 1
              """
            : "SELECT itinerary_id FROM fyi.economic_stop_proposal WHERE id = @id AND operator_id = @actor");
        lookup.Parameters.AddWithValue("actor", actor);
        lookup.Parameters.AddWithValue("id", id ?? firstProposal);
        return await lookup.ExecuteScalarAsync(ct) as Guid?;
    }

    /// <summary>A missing, ineligible or off-segment member makes the entire selection invalid.</summary>
    internal async Task<decimal?> LockMembersAsync(Guid actor, Guid route, Guid[] ids, CancellationToken ct)
    {
        await using var members = tx.Command($"""
            SELECT p.departure_stop_id, p.arrival_stop_id, p.price
            FROM fyi.economic_stop_proposal p
            WHERE p.itinerary_id = @route AND p.operator_id = @actor AND p.id = ANY(@ids)
              AND {ExperienceService.Selectable}
            ORDER BY p.id FOR SHARE OF p
            """);
        members.Parameters.AddWithValue("route", route);
        members.Parameters.AddWithValue("actor", actor);
        members.Parameters.AddWithValue("ids", ids);
        var count = 0;
        decimal total = 0;
        (Guid Departure, Guid Arrival)? segment = null;
        await using (var reader = await members.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                var current = (reader.GetGuid(0), reader.GetGuid(1));
                segment ??= current;
                if (segment != current) return null;
                total += reader.GetDecimal(2);
                count++;
            }
        }
        return count == ids.Length ? total : null;
    }

    /// <summary>The itinerary lock serializes submissions, reviews and owner deletion.</summary>
    internal async Task<(PackageOutcome Outcome, int Revision)> NextRevisionAsync(Guid actor, Guid id,
        int? expected, CancellationToken ct)
    {
        await using var read = tx.Command("""
            SELECT revision, status FROM fyi.experience_package
            WHERE package_id = @id AND operator_id = @actor AND deleted_at IS NULL
            ORDER BY revision DESC LIMIT 1
            """);
        read.Parameters.AddWithValue("id", id);
        read.Parameters.AddWithValue("actor", actor);
        await using var reader = await read.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return (PackageOutcome.NotFound, 0);
        var revision = reader.GetInt32(0);
        // US09 permits correcting the initial submission before its first review.
        if (revision > 1 && reader.GetString(1) == "pending") return (PackageOutcome.AlreadyPending, 0);
        if (expected.HasValue && expected != revision) return (PackageOutcome.Changed, 0);
        return (PackageOutcome.Saved, revision + 1);
    }

    internal async Task<Guid> SavePendingAsync(Guid actor, Guid? id, int revision, PackageInput input, decimal price,
        CancellationToken ct)
    {
        var versionId = Guid.NewGuid();
        var packageId = id ?? versionId;
        if (id.HasValue)
        {
            // Only a pending first submission can be superseded here. Approved offers stay live.
            await ArchiveAsync(packageId, "pending", ct);
        }

        await using var save = tx.Command("""
            INSERT INTO fyi.experience_package (id, package_id, revision, itinerary_id, operator_id, name, price,
                departure_stop_id, arrival_stop_id, departure_name, arrival_name)
            SELECT @version, @package, @revision, itinerary_id, operator_id, @name, @price,
                departure_stop_id, arrival_stop_id, departure_name, arrival_name
            FROM fyi.economic_stop_proposal WHERE id = @first AND operator_id = @actor;

            INSERT INTO fyi.experience_package_item (package_id, proposal_id, position, name, price)
            SELECT @version, p.id, items.position, p.name, p.price
            FROM unnest(@ids::uuid[]) WITH ORDINALITY AS items(item, position)
            JOIN fyi.economic_stop_proposal p ON p.id = items.item;
            """);
        save.Parameters.AddWithValue("package", packageId);
        save.Parameters.AddWithValue("version", versionId);
        save.Parameters.AddWithValue("revision", revision);
        save.Parameters.AddWithValue("name", input.Name);
        save.Parameters.AddWithValue("price", price);
        save.Parameters.AddWithValue("first", input.ExperienceIds[0]);
        save.Parameters.AddWithValue("ids", input.ExperienceIds);
        save.Parameters.AddWithValue("actor", actor);
        await save.ExecuteNonQueryAsync(ct);
        return packageId;
    }

    private async Task ArchiveAsync(Guid id, string status, CancellationToken ct)
    {
        await using var archive = tx.Command("""
            UPDATE fyi.experience_package SET archived_at = clock_timestamp()
            WHERE package_id = @id AND status = @status AND archived_at IS NULL AND deleted_at IS NULL
            """);
        archive.Parameters.AddWithValue("id", id);
        archive.Parameters.AddWithValue("status", status);
        await archive.ExecuteNonQueryAsync(ct);
    }

    internal async Task<bool> DeleteAsync(Guid actor, Guid id, CancellationToken ct)
    {
        await using var delete = tx.Command("""
            UPDATE fyi.experience_package SET deleted_at = clock_timestamp()
            WHERE package_id = @id AND operator_id = @actor AND deleted_at IS NULL
            """);
        delete.Parameters.AddWithValue("id", id);
        delete.Parameters.AddWithValue("actor", actor);
        return await delete.ExecuteNonQueryAsync(ct) > 0;
    }

    internal async Task<bool> DecideAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct)
    {
        // A stale or invalidated decision rolls back the archive in the very same transaction.
        if (approve) await ArchiveAsync(id, "approved", ct);
        await using var decision = tx.Command("""
            UPDATE fyi.experience_package
            SET status = @status, reviewed_by = @editor, reviewed_at = now(),
                rejection_reason = @reason, updated_at = clock_timestamp()
            WHERE package_id = @id AND itinerary_id = @route AND status = 'pending' AND revision = @revision
                AND archived_at IS NULL AND deleted_at IS NULL
            """);
        decision.Parameters.AddWithValue("status", approve ? "approved" : "rejected");
        decision.Parameters.AddWithValue("editor", editor);
        decision.Parameters.AddWithValue("reason", NpgsqlTypes.NpgsqlDbType.Text, (object?)reason ?? DBNull.Value);
        decision.Parameters.AddWithValue("id", id);
        decision.Parameters.AddWithValue("route", itineraryId);
        decision.Parameters.AddWithValue("revision", revision);
        return await decision.ExecuteNonQueryAsync(ct) == 1;
    }
}
