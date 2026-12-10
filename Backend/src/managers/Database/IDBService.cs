using GYI.DataModels.Entities;

using GYI.src.enumerations;
using DraftChanges = GYI.src.dataModels.DraftChanges;
using DraftStopChange = GYI.src.dataModels.DraftStopChange;
using DraftStopDetails = GYI.src.dataModels.DraftStopDetails;
using ProposalHistoryEntry = GYI.src.dataModels.ProposalHistoryEntry;

namespace GYI.Managers.Database;

/// <summary>
/// Defines the persistence operations the application performs against the <c>fyi</c> schema.
/// </summary>
/// <remarks>
/// Implementations exchange entity POCOs; they do not map domain types. Editor-scoped operations
/// accept the acting editor's identifier and only read or write rows that editor owns.
/// </remarks>
public interface IDBService
{
    /// <summary>
    /// Returns every catalog stop that is not owned by a draft itinerary, ordered by province,
    /// municipality, name, and identifier.
    /// </summary>
    Task<IReadOnlyList<Stop>> GetStopsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Inserts a fixed catalog stop proposed by an editor.
    /// </summary>
    /// <returns>The inserted stop, or <see langword="null"/> when a catalog stop with the same name,
    /// coordinates, or source URL already exists.</returns>
    Task<Stop?> CreateCatalogStopAsync(Guid editor, DraftStopDetails details, CancellationToken cancellationToken);

    /// <summary>Looks up an account and its role by normalized email.</summary>
    Task<UserAccount?> FindUserByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>Creates a user assigned to the Operator role, or returns null for a duplicate email.</summary>
    Task<UserAccount?> CreateOperatorAccountAsync(User user, CancellationToken cancellationToken);

    /// <summary>Lists all proposals owned by an operator, including withdrawn proposals.</summary>
    Task<IReadOnlyList<Stop>> GetOperatorProposalsAsync(Guid operatorId, CancellationToken cancellationToken);

    /// <summary>Creates an unpublished proposal owned by the operator.</summary>
    Task<Stop?> CreateOperatorProposalAsync(Guid operatorId, DraftStopDetails details, CancellationToken cancellationToken);

    /// <summary>Updates an owned proposal and returns false when it is missing or no longer editable.</summary>
    Task<bool> UpdateOperatorProposalAsync(
        Guid operatorId, Guid proposalId, DraftStopDetails details, CancellationToken cancellationToken);

    /// <summary>Withdraws an owned proposal. Returns false when it belongs to another account or is missing.</summary>
    Task<bool> WithdrawOperatorProposalAsync(
        Guid operatorId, Guid proposalId, CancellationToken cancellationToken);

    /// <summary>Approves a pending proposal as an editor.</summary>
    Task<bool> ApproveOperatorProposalAsync(Guid editorId, Guid proposalId, CancellationToken cancellationToken);

    /// <summary>Returns the audit history only when the proposal belongs to the operator.</summary>
    Task<IReadOnlyList<ProposalHistoryEntry>?> GetOperatorProposalHistoryAsync(
        Guid operatorId, Guid proposalId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns fixed, accepted catalog stops that have valid coordinates and text.
    /// </summary>
    /// <param name="ids">Stop identifiers to restrict the result to, or <see langword="null"/> for all fixed stops.</param>
    Task<IReadOnlyList<Stop>> GetFixedStopsAsync(Guid[]? ids, CancellationToken cancellationToken);

    /// <summary>
    /// Lists itineraries visible to an editor, or every confirmed itinerary when no editor is given.
    /// </summary>
    /// <param name="editor">The acting editor, or <see langword="null"/> to return only confirmed itineraries.</param>
    Task<IReadOnlyList<(Guid Id, string Title, ItineraryStatus Status)>> GetItinerariesAsync(
        Guid? editor, CancellationToken cancellationToken);

    /// <summary>
    /// Returns confirmed itineraries that accept economic stops, with their stops in visit order.
    /// </summary>
    Task<IReadOnlyList<StoredItinerary>> GetParticipationItinerariesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Loads one itinerary with its stops in visit order, when the given editor may see it.
    /// </summary>
    /// <returns>The itinerary and its stops, or <see langword="null"/> when it is missing or not visible to the editor.</returns>
    Task<StoredItinerary?> GetItineraryAsync(Guid? editor, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Publishes a pending itinerary owned by the editor.
    /// </summary>
    /// <returns><see cref="ItineraryWriteResult.Saved"/> on success; otherwise the reason the write failed.</returns>
    Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid editor, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Records whether a confirmed itinerary accepts economic stops, and its average trip price.
    /// </summary>
    /// <returns><see langword="true"/> when the itinerary was updated; otherwise <see langword="false"/>.</returns>
    Task<bool> UpdateParticipationAsync(Guid editor, Guid id, bool accepts, decimal? price, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts a new draft itinerary and its stop links in a single transaction.
    /// </summary>
    Task<ItineraryWriteResult> SaveItineraryAsync(
        Itinerary itinerary, DraftStopChange[] stops, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the editor.
    /// </summary>
    Task<ItineraryWriteResult> UpdateItineraryStopsAsync(
        Guid editor, Guid id, Guid[] stopIds, CancellationToken cancellationToken);

    /// <summary>
    /// Updates the details and stop selection of a draft itinerary owned by the editor.
    /// </summary>
    Task<ItineraryWriteResult> UpdateItineraryAsync(
        Guid editor, Guid id, DraftChanges changes, CancellationToken cancellationToken);
}

/// <summary>An account with its resolved database role.</summary>
public sealed record UserAccount(User User, string RoleName);

/// <summary>
/// An itinerary with its stops loaded in visit order.
/// </summary>
/// <param name="Metadata">The itinerary row.</param>
/// <param name="Stops">The itinerary's stops, ordered by the itinerary's stop links.</param>
public sealed record StoredItinerary(Itinerary Metadata, IReadOnlyList<Stop> Stops);

/// <summary>
/// The outcome of an itinerary write operation.
/// </summary>
public enum ItineraryWriteResult
{
    /// <summary>The write succeeded.</summary>
    Saved,

    /// <summary>Another itinerary already uses the requested title.</summary>
    TitleConflict,

    /// <summary>The itinerary does not exist or is not owned by the editor.</summary>
    NotFound,

    /// <summary>One or more selected fixed stops are no longer available.</summary>
    UnavailableStops,

    /// <summary>The selection contains duplicate stops.</summary>
    DuplicateStops,

    /// <summary>The itinerary lacks the fields or minimum stops required to publish it.</summary>
    IncompleteItinerary
}
