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
            ? "SELECT itinerary_id FROM fyi.experience_package WHERE id = @id AND operator_id = @actor"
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

    internal async Task<Guid?> SavePendingAsync(Guid actor, Guid? id, PackageInput input, decimal price,
        CancellationToken ct)
    {
        await using var save = tx.Command(id.HasValue ? """
            UPDATE fyi.experience_package b
            SET name = @name, price = @price, status = 'pending', revision = b.revision + 1,
                departure_stop_id = p.departure_stop_id, arrival_stop_id = p.arrival_stop_id,
                departure_name = p.departure_name, arrival_name = p.arrival_name,
                reviewed_by = NULL, reviewed_at = NULL, rejection_reason = NULL, updated_at = clock_timestamp()
            FROM fyi.economic_stop_proposal p
            WHERE p.id = @first AND b.id = @id AND b.operator_id = @actor AND b.itinerary_id = p.itinerary_id
              AND (@revision IS NULL OR b.revision = @revision)
            RETURNING b.id
            """ : """
            INSERT INTO fyi.experience_package (itinerary_id, operator_id, name, price,
                departure_stop_id, arrival_stop_id, departure_name, arrival_name)
            SELECT itinerary_id, operator_id, @name, @price, departure_stop_id, arrival_stop_id, departure_name, arrival_name
            FROM fyi.economic_stop_proposal WHERE id = @first AND operator_id = @actor
            RETURNING id
            """);
        save.Parameters.AddWithValue("name", input.Name);
        save.Parameters.AddWithValue("price", price);
        save.Parameters.AddWithValue("first", input.ExperienceIds[0]);
        save.Parameters.AddWithValue("actor", actor);
        if (id.HasValue)
        {
            save.Parameters.AddWithValue("id", id.Value);
            save.Parameters.AddWithValue("revision", NpgsqlTypes.NpgsqlDbType.Integer, (object?)input.Revision ?? DBNull.Value);
        }
        if (await save.ExecuteScalarAsync(ct) is not Guid packageId) return null;

        await using var replace = tx.Command("""
            DELETE FROM fyi.experience_package_item WHERE package_id = @package;
            INSERT INTO fyi.experience_package_item (package_id, proposal_id, position)
            SELECT @package, item, position FROM unnest(@ids::uuid[]) WITH ORDINALITY AS items(item, position);
            """);
        replace.Parameters.AddWithValue("package", packageId);
        replace.Parameters.AddWithValue("ids", input.ExperienceIds);
        await replace.ExecuteNonQueryAsync(ct);
        return packageId;
    }

    internal async Task<bool> DecideAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct)
    {
        await using var decision = tx.Command("""
            UPDATE fyi.experience_package
            SET status = @status, reviewed_by = @editor, reviewed_at = now(),
                rejection_reason = @reason, updated_at = clock_timestamp()
            WHERE id = @id AND itinerary_id = @route AND status = 'pending' AND revision = @revision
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
