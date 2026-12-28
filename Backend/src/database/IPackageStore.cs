using GYI.src.dataModels;

namespace FYI.Managers.Database;

public enum PackageOutcome { Saved, NotFound, InvalidExperiences, InvalidPrice, Closed, Changed, AlreadyPending }

public sealed record PackageResult(PackageOutcome Outcome, Guid? Id = null, decimal? MaximumPrice = null);

/// <summary>All writes are scoped to either the owning operator or the responsible editor.</summary>
public interface IPackageStore
{
    Task<IReadOnlyList<ExperiencePackage>> MineAsync(Guid actor, CancellationToken ct);
    Task<IReadOnlyList<PackageHistoryEntry>> HistoryAsync(Guid actor, Guid id, CancellationToken ct);
    Task<PackageResult> SaveAsync(Guid actor, Guid? id, PackageInput input, CancellationToken ct);
    Task<bool> DeleteAsync(Guid actor, Guid id, CancellationToken ct);
    Task<PackageOutcome> ReviewAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct);
}
