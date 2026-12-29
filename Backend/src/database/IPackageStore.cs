using GYI.src.dataModels;

namespace FYI.Managers.Database;

/// <summary>Distinguishes ownership, participation, revision and pricing failures for package writes.</summary>
public enum PackageOutcome { Saved, NotFound, InvalidExperiences, InvalidPrice, Closed, Changed, AlreadyPending }

/// <summary>Carries the saved package ID on success or the current price limit for an invalid discount.</summary>
public sealed record PackageResult(PackageOutcome Outcome, Guid? Id = null, decimal? MaximumPrice = null);

/// <summary>All writes are scoped to either the owning operator or the responsible editor.</summary>
public interface IPackageStore
{
    /// <summary>Lists the operator's latest submissions together with any earlier approvals still on sale.</summary>
    Task<IReadOnlyList<ExperiencePackage>> MineAsync(Guid actor, CancellationToken ct);

    /// <summary>Reads all revisions in descending order. An unknown or unowned package has an empty history.</summary>
    Task<IReadOnlyList<PackageHistoryEntry>> HistoryAsync(Guid actor, Guid id, CancellationToken ct);

    /// <summary>Creates a package for a null ID or submits a revision after locking the current members and prices.</summary>
    Task<PackageResult> SaveAsync(Guid actor, Guid? id, PackageInput input, CancellationToken ct);

    /// <summary>Marks the operator's package revisions as deleted and retains their history.</summary>
    Task<bool> DeleteAsync(Guid actor, Guid id, CancellationToken ct);

    /// <summary>Decides one pending revision and updates the public version atomically on approval.</summary>
    Task<PackageOutcome> ReviewAsync(Guid editor, Guid itineraryId, Guid id, int revision,
        bool approve, string? reason, CancellationToken ct);
}
