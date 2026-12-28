using GYI.src.dataModels;

namespace FYI.Managers.Database;

/// <summary>Persists economic stop proposals, proposal history, and each operator's notification inbox.</summary>
/// <remarks>
/// Operator operations are scoped by the proposer or recipient ID. Editorial operations are scoped by
/// itinerary ownership. Public reads expose approved optional experiences connected to current segments.
/// </remarks>
public interface IEconomicStopStore
{
    /// <summary>Lists confirmed itineraries open to proposals with at least one route segment.</summary>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>Eligible itinerary IDs and titles in title order.</returns>
    Task<IReadOnlyList<OpenItinerary>> GetOpenItinerariesAsync(CancellationToken ct);

    /// <summary>Searches open segments independently of the operator's saved preferences.</summary>
    Task<IReadOnlyList<Opportunity>> FindOpportunitiesAsync(ActivityArea area, CancellationToken ct);

    /// <summary>Replaces or clears the operator's search circle without affecting CAPs.</summary>
    Task SetActivityAreaAsync(Guid actor, ActivityArea? area, CancellationToken ct);

    /// <summary>Lists an operator's proposals, most recently changed first across all statuses.</summary>
    /// <param name="actor">The economic operator's user ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The operator's own proposals and their current revisions.</returns>
    Task<IReadOnlyList<EconomicStopProposal>> GetByOperatorAsync(Guid actor, CancellationToken ct);

    /// <summary>Reads an owned proposal's current state and archived versions in reverse chronological order.</summary>
    /// <param name="actor">The economic operator's user ID.</param>
    /// <param name="proposalId">The proposal ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The version history, or <see langword="null"/> when the proposal is missing or belongs to another operator.</returns>
    Task<IReadOnlyList<EconomicStopProposalHistoryEntry>?> GetHistoryAsync(
        Guid actor, Guid proposalId, CancellationToken ct);

    /// <summary>Reads a recipient's activity area, preference, and newest-first notifications.</summary>
    /// <param name="actor">The recipient operator's user ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The saved CAPs and notifications in the recipient's inbox.</returns>
    Task<OperatorInbox> GetInboxAsync(Guid actor, CancellationToken ct);

    /// <summary>Adds or removes a postal code from an operator's activity area idempotently.</summary>
    /// <param name="actor">The economic operator's user ID.</param>
    /// <param name="cap">A validated CAP represented as its numeric value.</param>
    /// <param name="active">Whether to add the CAP to the activity area.</param>
    /// <param name="ct">Cancels the database operation.</param>
    Task SetActivityCapAsync(Guid actor, int cap, bool active, CancellationToken ct);

    /// <summary>Marks a recipient's notification as read, preserving the initial read time on retries.</summary>
    /// <param name="actor">The recipient operator's user ID.</param>
    /// <param name="id">The notification ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>Whether the notification exists in the actor's inbox.</returns>
    Task<bool> ReadNotificationAsync(Guid actor, Guid id, CancellationToken ct);

    /// <summary>Saves the operator's preference for future opportunity notifications.</summary>
    /// <remarks>Editorial decision messages are delivered independently of this preference.</remarks>
    /// <param name="actor">The economic operator's user ID.</param>
    /// <param name="enabled">Whether to deliver notices for matching CAPs or radius.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>Whether a preference was saved for the actor.</returns>
    Task<bool> SetNotificationsEnabledAsync(Guid actor, bool enabled, CancellationToken ct);

    /// <summary>Lists proposals for an owned itinerary with pending proposals first.</summary>
    /// <param name="editor">The requesting editor's user ID.</param>
    /// <param name="id">The itinerary ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The proposals, or <see langword="null"/> when the itinerary is missing or belongs to another editor.</returns>
    Task<IReadOnlyList<EconomicStopProposal>?> GetForEditorAsync(Guid editor, Guid id, CancellationToken ct);

    /// <summary>Lists approved variants that still belong to a segment of a confirmed route.</summary>
    /// <param name="id">The itinerary ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>Public experience details in submission order, including each variant's segment and price.</returns>
    Task<IReadOnlyList<EconomicStopVariant>> GetPublicVariantsAsync(Guid id, CancellationToken ct);

    /// <summary>Creates a pending proposal for an open confirmed itinerary and one of its directed segments.</summary>
    /// <param name="actor">The submitting operator's user ID.</param>
    /// <param name="input">Validated experience details and target segment.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome and the new proposal ID when saved.</returns>
    Task<(ProposalWriteResult Result, Guid? Id)> SubmitAsync(Guid actor, EconomicStopInput input, CancellationToken ct);

    /// <summary>Creates a pending copy on another segment. The callback applies and validates changes
    /// against the locked, owned source. A null result cancels the write.</summary>
    Task<(ProposalWriteResult Result, Guid? Id)> CopyAsync(Guid actor, Guid proposalId, Guid itineraryId,
        Func<EconomicStopVariant, EconomicStopInput?> prepareCopy, CancellationToken ct);

    /// <summary>Creates a pending proposal linked to an owned rejected proposal on an open itinerary.</summary>
    /// <remarks>The source stays rejected. Any previous direct resubmission must be rejected before another is allowed.</remarks>
    /// <param name="actor">The submitting operator's user ID.</param>
    /// <param name="proposalId">The rejected proposal to resubmit.</param>
    /// <param name="input">Validated experience details and a directed segment on the same itinerary.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome and the new proposal ID when saved.</returns>
    Task<(ProposalWriteResult Result, Guid? Id)> ResubmitAsync(Guid actor, Guid proposalId,
        EconomicStopInput input, CancellationToken ct);

    /// <summary>Sets or clears the cancellation term on an owned proposal without changing moderation.</summary>
    Task<bool> SetCancellationDeadlineAsync(Guid actor, Guid proposalId, int? hours, CancellationToken ct);

    /// <summary>Revises an owned proposal. Only changes to the moderated content require a new review.</summary>
    /// <param name="actor">The proposing operator's user ID.</param>
    /// <param name="proposalId">The proposal ID.</param>
    /// <param name="revision">The version read by the operator. A stale version prevents the write.</param>
    /// <param name="input">Replacement details and segment on the proposal's original itinerary.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome. Changes to content or segment create a new revision and archive the previous state.</returns>
    Task<ProposalWriteResult> ReviseAsync(Guid actor, Guid proposalId, int revision,
        EconomicStopInput input, CancellationToken ct);

    /// <summary>Marks an owned proposal as withdrawn so it disappears from the public choices.</summary>
    /// <param name="actor">The proposing operator's user ID.</param>
    /// <param name="proposalId">The proposal ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>Removed proposals cannot be withdrawn. Repeating a withdrawal succeeds.</returns>
    Task<ProposalWriteResult> WithdrawAsync(Guid actor, Guid proposalId, CancellationToken ct);

    /// <summary>Reviews the specified pending revision for an itinerary owned by the editor.</summary>
    /// <remarks>Approvals require open participation and an existing segment. Each decision and its notice are saved atomically.</remarks>
    /// <param name="editor">The reviewing editor's user ID.</param>
    /// <param name="id">The itinerary ID.</param>
    /// <param name="proposalId">The proposal ID.</param>
    /// <param name="revision">The revision the editor reviewed.</param>
    /// <param name="approve">Whether to approve the proposal.</param>
    /// <param name="rejectionReason">The validated message for a rejection, or <see langword="null"/> for approval.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome, including rejection of stale decisions.</returns>
    Task<ProposalWriteResult> ReviewAsync(Guid editor, Guid id, Guid proposalId, int revision,
        bool approve, string? rejectionReason, CancellationToken ct);

    /// <summary>Marks an approved experience as removed while retaining its proposal and history.</summary>
    /// <param name="editor">The owning editor's user ID.</param>
    /// <param name="id">The itinerary ID.</param>
    /// <param name="proposalId">The proposal ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>Whether the editor owns the itinerary and the proposal is approved or already removed.</returns>
    Task<bool> RemoveAsync(Guid editor, Guid id, Guid proposalId, CancellationToken ct);
}
