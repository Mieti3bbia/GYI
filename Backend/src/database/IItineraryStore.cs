using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.Managers.Database;

/// <summary>Persists editor-owned itineraries and catalog stops and reads the published routes.</summary>
/// <remarks>
/// Editors are scoped by the authenticated user ID. Read methods also support an anonymous scope
/// that exposes confirmed itineraries. Route replacements commit the editorial data and the ordered
/// stops together.
/// </remarks>
public interface IItineraryStore
{
    /// <summary>Adds a fixed, accepted stop to the shared catalog.</summary>
    /// <param name="editor">The proposing and approving editor's user ID.</param>
    /// <param name="details">Validated stop metadata and coordinates.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The stored stop with its audit fields, or <see langword="null"/> on a catalog uniqueness conflict.</returns>
    Task<Stop?> CreateCatalogStopAsync(Guid editor, DraftStopDetails details, CancellationToken ct);

    /// <summary>Lists shared stops by province, municipality, and name.</summary>
    /// <param name="fixedOnly">Whether to require an accepted, eligible fixed stop.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The matching catalog stops. Stops created inside an itinerary stay out of the catalog.</returns>
    Task<IReadOnlyList<Stop>> GetStopsAsync(bool fixedOnly, CancellationToken ct);

    /// <summary>Lists the itineraries visible in the selected scope, most recently created first.</summary>
    /// <param name="editor">The owner's user ID, or <see langword="null"/> for the confirmed public catalog.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <param name="query">Words that must each be present in the title or description.</param>
    /// <param name="theme">Optional exact theme, ignoring case and surrounding spaces.</param>
    /// <returns>Matching entries with their theme and description preview.</returns>
    Task<IReadOnlyList<ItineraryListing>> GetItinerariesAsync(
        Guid? editor, CancellationToken ct, string? query = null, string? theme = null);

    /// <summary>Reads an itinerary and its stops in visit order.</summary>
    /// <param name="editor">The owner's user ID, or <see langword="null"/> for confirmed public access.</param>
    /// <param name="id">The itinerary ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The visible itinerary, or <see langword="null"/> if it is missing or outside this scope.</returns>
    Task<Itinerary?> GetItineraryAsync(Guid? editor, Guid id, CancellationToken ct);

    /// <summary>Deletes an owned itinerary, its stop links, and the private stops it owns in one transaction.</summary>
    /// <param name="editor">The requesting editor's user ID.</param>
    /// <param name="id">The itinerary ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>
    /// <see cref="ItineraryWriteResult.Saved"/> on success, <see cref="ItineraryWriteResult.NotFound"/> outside
    /// the editor's scope, or <see cref="ItineraryWriteResult.HasDependencies"/> if a reference prevents deletion.
    /// </returns>
    Task<ItineraryWriteResult> DeleteItineraryAsync(Guid editor, Guid id, CancellationToken ct);

    /// <summary>Creates a pending itinerary and commits its initial stop sequence with it.</summary>
    /// <param name="editor">The creating editor's user ID.</param>
    /// <param name="fields">The title, theme, description, and geographic area.</param>
    /// <param name="stops">At least two distinct stops in visit order. Entries can reference eligible stops or supply new ones.</param>
    /// <param name="acceptsEconomicStops">The participation setting to use when the draft is published.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome and the new ID on success. A rejected write returns the default ID.</returns>
    Task<(ItineraryWriteResult Result, Guid Id)> CreateItineraryAsync(Guid editor,
        ItineraryFields fields, DraftStopChange[] stops, bool acceptsEconomicStops, CancellationToken ct);

    /// <summary>Creates a closed draft from a prefilled form, without copying economic proposals.</summary>
    /// <param name="editor">The editor who must own the source and will own the new draft.</param>
    /// <param name="sourceId">The source itinerary owned by the editor.</param>
    /// <param name="fields">The editorial fields after any changes to the prefilled form.</param>
    /// <param name="stops">The chosen visit order. Private stops taken from the source get new IDs.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome and the new ID on success. A rejected write returns the default ID.</returns>
    Task<(ItineraryWriteResult Result, Guid Id)> DuplicateItineraryAsync(Guid editor, Guid sourceId,
        ItineraryFields fields, DraftStopChange[] stops, CancellationToken ct);

    /// <summary>Applies a revision to a confirmed itinerary under its existing ID.</summary>
    /// <remarks>
    /// A change to the route or editorial fields returns the itinerary to pending. A participation-only
    /// change keeps it confirmed. Route changes mark pending and approved proposals on removed segments as obsolete.
    /// </remarks>
    /// <param name="editor">The owning editor's user ID.</param>
    /// <param name="id">The confirmed itinerary ID.</param>
    /// <param name="stops">The replacement visit sequence.</param>
    /// <param name="fields">Replacement metadata, or <see langword="null"/> to keep the current fields.</param>
    /// <param name="acceptsEconomicStops">
    /// The requested participation setting. When omitted, a route change closes participation and
    /// an unchanged route keeps the current setting.
    /// </param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome, including route validation and duplicate itinerary checks.</returns>
    Task<ItineraryWriteResult> ProposeRevisionAsync(Guid editor, Guid id, DraftStopChange[] stops,
        ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct);

    /// <summary>Updates an owned draft or withdrawn itinerary and replaces its stop sequence atomically.</summary>
    /// <param name="editor">The owning editor's user ID.</param>
    /// <param name="id">The itinerary ID.</param>
    /// <param name="expectedStatus">The private state in which the editor opened the form.</param>
    /// <param name="stops">At least two distinct stops in visit order.</param>
    /// <param name="fields">Replacement metadata, or <see langword="null"/> to keep the current fields.</param>
    /// <param name="acceptsEconomicStops">The new participation setting, or <see langword="null"/> to keep it.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome. Published itineraries and stale forms are outside this operation's scope.</returns>
    Task<ItineraryWriteResult> UpdatePrivateAsync(Guid editor, Guid id, ItineraryStatus expectedStatus,
        DraftStopChange[] stops, ItineraryFields? fields, bool? acceptsEconomicStops, CancellationToken ct);

    /// <summary>Publishes an owned draft after checking its fields, fixed stops, and equivalent published itineraries.</summary>
    /// <param name="editor">The owning editor's user ID.</param>
    /// <param name="id">The itinerary ID.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>The write outcome. Reconfirming an already confirmed itinerary succeeds.</returns>
    Task<ItineraryWriteResult> ConfirmItineraryAsync(Guid editor, Guid id, CancellationToken ct);

    /// <summary>Removes an owned publication from the catalog and closes participation without deleting data.</summary>
    Task<ItineraryWriteResult> WithdrawItineraryAsync(Guid editor, Guid id, CancellationToken ct);

    /// <summary>Revalidates and publishes an owned withdrawn itinerary with participation closed.</summary>
    Task<ItineraryWriteResult> RepublishItineraryAsync(Guid editor, Guid id, CancellationToken ct);

    /// <summary>Changes economic participation on an owned confirmed itinerary.</summary>
    /// <param name="editor">The owning editor's user ID.</param>
    /// <param name="id">The confirmed itinerary ID.</param>
    /// <param name="accepts">Whether the itinerary accepts proposals. Opening requires at least two distinct linked stops.</param>
    /// <param name="ct">Cancels the database operation.</param>
    /// <returns>Whether a confirmed itinerary matching the scope and opening requirements was updated.</returns>
    Task<bool> UpdateParticipationAsync(
        Guid editor, Guid id, bool accepts, CancellationToken ct);

    /// <summary>Changes the ranking only for a current, directed segment of the editor's itinerary.</summary>
    Task<ItineraryWriteResult> SetRankingAsync(Guid editor, Guid id, Guid departure, Guid arrival, bool enabled,
        CancellationToken ct);
}
