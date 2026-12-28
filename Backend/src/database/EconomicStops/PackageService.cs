using GYI.src.dataModels;
using Npgsql;

namespace FYI.Managers.Database;

/// <summary>One package operation within the store's transaction, using the same lock order as proposals.</summary>
internal sealed class PackageService(NpgsqlTransaction tx)
{
    private readonly PackageWrite write = new(tx);

    internal async Task<PackageResult> SaveAsync(Guid actor, Guid? id, PackageInput input, CancellationToken ct)
    {
        if (!PackageInput.HasDistinctMembers(input.ExperienceIds))
            return new(PackageOutcome.InvalidExperiences);

        var route = id is Guid packageId
            ? await write.FindPackageRouteAsync(actor, packageId, ct)
            : await write.FindProposalRouteAsync(actor, input.ExperienceIds[0], ct);
        if (!route.HasValue)
            return new(id.HasValue ? PackageOutcome.NotFound : PackageOutcome.InvalidExperiences);

        var participation = await ItineraryService.LockParticipationAsync(tx, route.Value, null, ct);
        if (participation == Participation.NotFound) return new(PackageOutcome.NotFound);
        if (!id.HasValue && participation == Participation.Closed) return new(PackageOutcome.Closed);

        var revision = 1;
        if (id.HasValue)
        {
            var latest = await write.ReadLatestAsync(actor, id.Value, ct);
            if (latest is null) return new(PackageOutcome.NotFound);
            var (current, pending) = latest.Value;
            // The first submission may be corrected. A pending modification must be decided first.
            if (current > 1 && pending) return new(PackageOutcome.AlreadyPending);
            if (input.Revision is int expected && expected != current) return new(PackageOutcome.Changed);
            revision = current + 1;
        }

        if (await write.LockMembersAsync(actor, route.Value, input.ExperienceIds, ct) is not decimal total)
            return new(PackageOutcome.InvalidExperiences);
        if (input.DiscountedPrice(total) is not decimal price)
            return new(PackageOutcome.InvalidPrice, MaximumPrice: Math.Max(0, total - 0.01m));

        var saved = await write.SavePendingAsync(actor, id, revision, input, price, ct);
        return new(PackageOutcome.Saved, saved);
    }

    internal async Task<bool> DeleteAsync(Guid actor, Guid id, CancellationToken ct)
    {
        if (await write.FindPackageRouteAsync(actor, id, ct) is not Guid route) return false;
        if (await ItineraryService.LockParticipationAsync(tx, route, null, ct) == Participation.NotFound)
            return false;
        return await write.DeleteAsync(actor, id, ct);
    }

    internal async Task<PackageOutcome> ReviewAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct)
    {
        var participation = await ItineraryService.LockParticipationAsync(tx, itineraryId, editor, ct);
        if (participation == Participation.NotFound) return PackageOutcome.NotFound;
        if (approve && participation == Participation.Closed) return PackageOutcome.Closed;

        var decided = await write.DecideAsync(editor, itineraryId, id, revision, approve, reason, ct);
        if (!decided) return PackageOutcome.Changed;
        if (revision > 1) await ReviewNotifications.PackageAsync(tx, id, revision, ct);
        return PackageOutcome.Saved;
    }
}
