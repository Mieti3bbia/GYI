using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Package eligibility is evaluated on locked proposals, before any write.</summary>
public sealed class PackageStore(NpgsqlDataSource dataSource) : IPackageStore
{
    public async Task<IReadOnlyList<ExperiencePackage>> MineAsync(Guid actor, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand(PackageRows.ForOperator);
        command.Parameters.AddWithValue("actor", actor);
        await using var reader = await command.ExecuteReaderAsync(ct);
        return await PackageRows.ReadAsync(reader, ct);
    }

    public Task<PackageResult> SaveAsync(Guid actor, Guid? id, PackageInput input, CancellationToken ct) =>
        dataSource.WriteAsync(tx => SaveAsync(tx, actor, id, input, ct),
            result => result.Outcome == PackageOutcome.Saved, ct);

    private static async Task<PackageResult> SaveAsync(NpgsqlTransaction tx, Guid actor, Guid? id,
        PackageInput input, CancellationToken ct)
    {
        if (input.ExperienceIds.Length < 2 || input.ExperienceIds.Distinct().Count() != input.ExperienceIds.Length)
            return new(PackageOutcome.InvalidExperiences);

        // Derive the itinerary from an owned record. An edit cannot move an offer to someone else's route.
        await using var lookup = tx.Command(id.HasValue
            ? "SELECT itinerary_id FROM fyi.experience_package WHERE id = @id AND operator_id = @actor"
            : "SELECT itinerary_id FROM fyi.economic_stop_proposal WHERE id = @id AND operator_id = @actor");
        lookup.Parameters.AddWithValue("actor", actor);
        lookup.Parameters.AddWithValue("id", id ?? input.ExperienceIds[0]);
        if (await lookup.ExecuteScalarAsync(ct) is not Guid route)
            return new(id.HasValue ? PackageOutcome.NotFound : PackageOutcome.InvalidExperiences);

        var participation = await ItineraryService.LockParticipationAsync(tx, route, null, ct);
        if (participation == Participation.NotFound) return new(PackageOutcome.NotFound);
        // As with single experiences, closing participation stops new submissions, not corrections.
        if (!id.HasValue && participation == Participation.Closed) return new(PackageOutcome.Closed);

        // Use the same lock order as proposal revision: itinerary, proposals, package.
        await using var members = tx.Command($"""
            SELECT p.departure_stop_id, p.arrival_stop_id, p.price
            FROM fyi.economic_stop_proposal p
            WHERE p.itinerary_id = @route AND p.operator_id = @actor AND p.id = ANY(@ids)
              AND {ExperienceService.Selectable}
            ORDER BY p.id FOR SHARE OF p
            """);
        members.Parameters.AddWithValue("route", route);
        members.Parameters.AddWithValue("actor", actor);
        members.Parameters.AddWithValue("ids", input.ExperienceIds);
        var count = 0;
        decimal total = 0;
        (Guid Departure, Guid Arrival)? segment = null;
        await using (var reader = await members.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                var current = (reader.GetGuid(0), reader.GetGuid(1));
                segment ??= current;
                if (segment != current) return new(PackageOutcome.InvalidExperiences);
                total += reader.GetDecimal(2);
                count++;
            }
        }
        if (count != input.ExperienceIds.Length) return new(PackageOutcome.InvalidExperiences);
        if (input.Price is not decimal price || price <= 0 || price >= total || decimal.Round(price, 2) != price)
            return new(PackageOutcome.InvalidPrice, MaximumPrice: Math.Max(0, total - 0.01m));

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
        if (await save.ExecuteScalarAsync(ct) is not Guid packageId) return new(PackageOutcome.Changed);

        await using var replace = tx.Command("""
            DELETE FROM fyi.experience_package_item WHERE package_id = @package;
            INSERT INTO fyi.experience_package_item (package_id, proposal_id, position)
            SELECT @package, item, position FROM unnest(@ids::uuid[]) WITH ORDINALITY AS items(item, position);
            """);
        replace.Parameters.AddWithValue("package", packageId);
        replace.Parameters.AddWithValue("ids", input.ExperienceIds);
        await replace.ExecuteNonQueryAsync(ct);
        return new(PackageOutcome.Saved, packageId);
    }

    public async Task<bool> DeleteAsync(Guid actor, Guid id, CancellationToken ct)
    {
        await using var delete = dataSource.CreateCommand(
            "DELETE FROM fyi.experience_package WHERE id = @id AND operator_id = @actor");
        delete.Parameters.AddWithValue("id", id);
        delete.Parameters.AddWithValue("actor", actor);
        return await delete.ExecuteNonQueryAsync(ct) == 1;
    }

    public Task<PackageOutcome> ReviewAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct) =>
        dataSource.WriteAsync(async tx =>
        {
            var participation = await ItineraryService.LockParticipationAsync(tx, itineraryId, editor, ct);
            if (participation == Participation.NotFound) return PackageOutcome.NotFound;
            if (approve && participation == Participation.Closed) return PackageOutcome.Closed;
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
            return await decision.ExecuteNonQueryAsync(ct) == 1 ? PackageOutcome.Saved : PackageOutcome.Changed;
        }, result => result == PackageOutcome.Saved, ct);
}
