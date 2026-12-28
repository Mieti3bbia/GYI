using Npgsql;

namespace FYI.Managers.Database;

/// <summary>Record each notice inside the transaction that decided the proposal or package.</summary>
internal static class ReviewNotifications
{
    /// <summary>
    /// Copy the reviewed row while the transaction holds its lock. A later revision must not
    /// change the segment, name or reason already delivered to the operator.
    /// </summary>
    internal static async Task ProposalAsync(NpgsqlTransaction transaction, Guid proposalId, CancellationToken ct)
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

    internal static async Task PackageAsync(NpgsqlTransaction transaction, Guid packageId, int revision,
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
}
