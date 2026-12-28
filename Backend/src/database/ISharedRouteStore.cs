using GYI.src.dataModels;

namespace FYI.Managers.Database;

public enum SharedRouteStatus { Available, Invalid, Withdrawn, Unpublished }

/// <summary>Stores a visitor's selection without an identity, price snapshot or editable proposal data.</summary>
public interface ISharedRouteStore
{
    /// <summary>Returns null if the itinerary or any requested experience is no longer selectable.</summary>
    Task<RouteReference?> CreateAsync(Guid itineraryId, Guid[] experienceIds, Guid[] packageIds,
        int[]? packageRevisions, CancellationToken ct);

    Task<VisitSelection?> PreviewAsync(Guid itineraryId, Guid[] experienceIds, Guid[] packageIds,
        int[]? packageRevisions, CancellationToken ct);

    /// <summary>Expired and unknown references are indistinguishable and return no route data.</summary>
    Task<(SharedRouteStatus Status, SharedRoute? Route)> ResolveAsync(Guid reference, CancellationToken ct);
}
