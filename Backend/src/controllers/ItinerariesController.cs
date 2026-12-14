using FYI.Application;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using FYI.Managers.Database;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace FYI.Controllers;

/// <summary>
/// Manages draft and confirmed itineraries for the acting editor, and exposes confirmed ones publicly.
/// </summary>
[ApiController]
[Authorize(Roles = SecurityManager.EditorRole)]
[Route("api/itineraries")]
public sealed class ItinerariesController(IItineraryStore database, IEconomicStopStore proposals,
    SecurityManager security) : ControllerBase
{
    /// <summary>
    /// Creates a pending draft, optionally from an itinerary owned by the acting editor.
    /// </summary>
    /// <param name="input">The itinerary details and stop selection.</param>
    /// <returns>201 with the new summary, 404 when the source is inaccessible, 409 for a duplicate itinerary, or 400 for invalid input.</returns>
    [HttpPost]
    public async Task<ActionResult<ItinerarySummary>> Create(CreateDraft input, CancellationToken ct)
    {
        ValidateItinerary(input.Title, input.Theme, input.Description, input.GeographicArea);
        if (input.Stops is not null && input.StopIds is not null)
            ModelState.AddModelError("stops", "Invia una sola selezione di tappe.");
        var stops = ReadSelection(input.Stops ?? CatalogSelection(input.StopIds ?? []));
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var fields = new ItineraryFields(input.Title!, input.Theme!.Value, input.Description!, input.GeographicArea!);
        var editor = security.AuthorizeEditor();
        var (result, id) = input.SourceItineraryId is Guid sourceId
            ? await database.DuplicateItineraryAsync(editor, sourceId, fields, stops, ct)
            : await database.CreateItineraryAsync(editor, fields, stops, input.Participation?.AcceptsEconomicStops ?? false, ct);
        if (input.SourceItineraryId.HasValue && result == ItineraryWriteResult.NotFound)
            return Problem(statusCode: StatusCodes.Status404NotFound,
                detail: "L’itinerario originale non esiste più o non è accessibile.");

        return result == ItineraryWriteResult.Saved
            ? CreatedAtAction(nameof(Detail), new { id }, new ItinerarySummary(id, fields.Title, ItineraryStatus.Pending))
            : WriteResponse(result);
    }

    /// <summary>
    /// Returns the acting editor's pending and confirmed itineraries.
    /// </summary>
    [HttpGet("mine")]
    public Task<ActionResult<IReadOnlyList<ItinerarySummary>>> Mine(CancellationToken ct) =>
        ListItineraries(security.AuthorizeEditor(), ct);

    /// <summary>
    /// Returns one itinerary visible to the acting editor.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <returns>The itinerary detail, or 404 when it is missing or not owned by the editor.</returns>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ItineraryDetail>> Detail(Guid id, CancellationToken ct)
    {
        var editor = security.AuthorizeEditor();
        var itinerary = await database.GetItineraryAsync(editor, id, ct);
        if (itinerary is null) return NotFound();
        var editorProposals = await proposals.GetForEditorAsync(editor, id, ct);
        return editorProposals is null ? NotFound() : ItineraryResponse(itinerary, editorProposals: editorProposals);
    }

    /// <summary>
    /// Permanently deletes a draft or published itinerary owned by the acting editor.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        await database.DeleteItineraryAsync(security.AuthorizeEditor(), id, ct) switch
        {
            ItineraryWriteResult.Saved => NoContent(),
            ItineraryWriteResult.HasDependencies => Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "L’itinerario è collegato a dati ancora in uso e non può essere eliminato."),
            _ => NotFound()
        };

    /// <summary>
    /// Searches confirmed itineraries anonymously, combining words with an optional theme.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("public")]
    public async Task<ActionResult<IReadOnlyList<ItineraryListing>>> Public(CancellationToken ct,
        [FromQuery] string? q = null, [FromQuery] string? theme = null) =>
        Ok(await database.GetItinerariesAsync(null, ct, q, theme));

    /// <summary>
    /// Returns one confirmed itinerary for anonymous access.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <returns>The itinerary detail, or 404 when it is missing or not confirmed.</returns>
    [AllowAnonymous]
    [HttpGet("public/{id:guid}")]
    public async Task<ActionResult<ItineraryDetail>> PublicDetail(Guid id, CancellationToken ct)
    {
        var itinerary = await database.GetItineraryAsync(null, id, ct);
        if (itinerary is null) return NotFound();
        return ItineraryResponse(itinerary, await proposals.GetPublicVariantsAsync(id, ct));
    }

    /// <summary>
    /// Updates the details and stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <returns>204 on success, 409 for a duplicate itinerary, or 404 when it is missing or not owned.</returns>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateDraft input, CancellationToken ct)
    {
        ValidateItinerary(input.Title, input.Theme, input.Description, input.GeographicArea);
        var stops = ReadSelection(input.Stops);
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var draftFields = new ItineraryFields(input.Title!, input.Theme!.Value, input.Description!, input.GeographicArea!);
        var result = await database.UpdateDraftAsync(security.AuthorizeEditor(), id,
            stops, draftFields, input.Participation?.AcceptsEconomicStops, ct);
        return WriteResponse(result);
    }

    /// <summary>
    /// Updates a published itinerary and returns it to draft if the details or route change.
    /// </summary>
    [HttpPut("{id:guid}/revision")]
    public async Task<IActionResult> ProposeRevision(Guid id, RevisePublishedItinerary input, CancellationToken ct)
    {
        var stops = ReadSelection(input.Stops);
        if (input.Fields is { } fields)
            ValidateItinerary(fields.Title, fields.Theme, fields.Description, fields.GeographicArea);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await database.ProposeRevisionAsync(security.AuthorizeEditor(), id,
            stops, input.Fields, input.Participation?.AcceptsEconomicStops, ct);
        return WriteResponse(result);
    }

    /// <summary>
    /// Publishes a draft itinerary owned by the acting editor.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <returns>204 on success, 409 when the itinerary is incomplete, has unavailable stops, or is a duplicate,
    /// or 404 when it is missing or not owned.</returns>
    [HttpPut("{id:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid id, CancellationToken ct) =>
        await database.ConfirmItineraryAsync(security.AuthorizeEditor(), id, ct) switch
        {
            ItineraryWriteResult.Saved => NoContent(),
            ItineraryWriteResult.IncompleteItinerary or ItineraryWriteResult.UnavailableStops =>
                Problem(statusCode: StatusCodes.Status409Conflict,
                    detail: "Per pubblicare servono titolo, tema, descrizione e almeno due tappe fisse valide e distinte."),
            ItineraryWriteResult.DuplicateItinerary => Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Esiste già un itinerario pubblicato con questo titolo di origine e le stesse tappe nello stesso ordine. " +
                    "Cambia il titolo o il percorso prima di confermare."),
            _ => NotFound()
        };

    /// <summary>
    /// Sets whether a confirmed itinerary accepts economic stops.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <param name="input">The participation values.</param>
    /// <returns>204 on success, or 404 when the itinerary is missing or not owned.</returns>
    [HttpPut("{id:guid}/participation")]
    public async Task<IActionResult> UpdateParticipation(Guid id, ParticipationInput input, CancellationToken ct) =>
        await database.UpdateParticipationAsync(security.AuthorizeEditor(), id, input.AcceptsEconomicStops!.Value, ct)
            ? NoContent() : NotFound();

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <param name="input">The catalog stop identifiers in visit order.</param>
    /// <returns>204 on success, 400 for an invalid selection, 404 when missing or not owned, or 409 for a duplicate itinerary.</returns>
    [HttpPut("{id:guid}/stops")]
    public async Task<IActionResult> UpdateStops(Guid id, UpdateDraftStops input, CancellationToken ct)
    {
        ValidateMinimumStops(input.StopIds.Length);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await database.UpdateDraftAsync(security.AuthorizeEditor(), id,
            CatalogSelection(input.StopIds), fields: null, acceptsEconomicStops: null, ct);
        return WriteResponse(result);
    }

    private async Task<ActionResult<IReadOnlyList<ItinerarySummary>>> ListItineraries(Guid? editor, CancellationToken ct)
    {
        var itineraries = await database.GetItinerariesAsync(editor, ct);
        return Ok(itineraries.Select(item => new ItinerarySummary(item.Id, item.Title, item.Status)));
    }

    private ActionResult WriteResponse(ItineraryWriteResult result) => result switch
    {
        ItineraryWriteResult.Saved => NoContent(),
        ItineraryWriteResult.DuplicateItinerary => Problem(statusCode: StatusCodes.Status409Conflict,
            detail: "Esiste già un itinerario con lo stesso titolo e le stesse tappe nello stesso ordine."),
        ItineraryWriteResult.UnavailableStops => InvalidStops("Una o più tappe fisse non sono disponibili."),
        ItineraryWriteResult.DuplicateStops => InvalidStops("Scegli tappe fisse distinte."),
        ItineraryWriteResult.IncompleteItinerary => InvalidStops("Aggiungi almeno due tappe fisse distinte."),
        ItineraryWriteResult.NotPublished => Problem(statusCode: StatusCodes.Status409Conflict,
            detail: "L’itinerario non è più pubblicato. Aggiorna l’elenco degli itinerari."),
        ItineraryWriteResult.InvalidRevision => InvalidStops("Modifica i dati dell’itinerario o l’elenco delle tappe."),
        _ => NotFound()
    };

    private ActionResult InvalidStops(string message)
    {
        ModelState.AddModelError("stopIds", message);
        return ValidationProblem(ModelState);
    }

    private static ItineraryDetail ItineraryResponse(Itinerary itinerary,
        IReadOnlyList<EconomicStopVariant>? variants = null, IReadOnlyList<EconomicStopProposal>? editorProposals = null) =>
        new(itinerary.Id, itinerary.Title, itinerary.Theme, itinerary.Description, itinerary.GeographicArea,
            itinerary.Status, itinerary.Stops, itinerary.GetSegments(), itinerary.AcceptsEconomicStops, variants ?? [], editorProposals);

    private void ValidateItinerary(string? title, ItineraryTheme? theme, string? description, string? geographicArea)
    {
        StopInputValidation.ValidateText(ModelState, "title", title);
        if (theme is null || !Enum.IsDefined(theme.Value))
            ModelState.AddModelError("theme", "Seleziona un tema tra quelli disponibili.");
        StopInputValidation.ValidateText(ModelState, "description", description);
        StopInputValidation.ValidateText(ModelState, "geographicArea", geographicArea);
    }

    private DraftStopChange[] ReadSelection(DraftStopChange?[] stops)
    {
        ValidateMinimumStops(stops.Length);
        var selection = new DraftStopChange[stops.Length];
        for (var index = 0; index < stops.Length; index++)
        {
            var stop = stops[index];
            var field = $"stops[{index}]";
            if (stop is null || (stop.StopId is null && stop.Details is null))
            {
                ModelState.AddModelError(field, "Seleziona una tappa o inserisci i suoi dati.");
                continue;
            }
            if (stop.Details is { } details)
                StopInputValidation.Validate(ModelState, details, field + ".");
            selection[index] = stop;
        }
        return selection;
    }

    private void ValidateMinimumStops(int count)
    {
        if (count < 2) ModelState.AddModelError("stopIds", "Aggiungi almeno due tappe fisse distinte.");
    }

    private static DraftStopChange[] CatalogSelection(Guid[] stopIds) =>
        stopIds.Select(id => new DraftStopChange(id, null)).ToArray();
}

/// <summary>
/// The input for creating a draft itinerary.
/// </summary>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers.</param>
/// <param name="StopIds">Existing catalog stop identifiers in visit order, mutually exclusive with <paramref name="Stops"/>.</param>
/// <param name="Stops">Stop selections that may include new stops, mutually exclusive with <paramref name="StopIds"/>.</param>
/// <param name="Participation">Optional participation settings for a draft created from scratch.</param>
/// <param name="SourceItineraryId">The source of the prefilled draft. It must still be owned by the editor at save time.</param>
public sealed record CreateDraft(string? Title, ItineraryTheme? Theme, string? Description, string? GeographicArea,
    Guid[]? StopIds, DraftStopChange?[]? Stops, ParticipationInput? Participation = null, Guid? SourceItineraryId = null);

/// <summary>
/// The input for updating a draft itinerary's details and stop selection.
/// </summary>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers.</param>
/// <param name="Stops">The stop selections in visit order.</param>
/// <param name="Participation">Optional participation settings for publication.</param>
public sealed record UpdateDraft(string? Title, ItineraryTheme? Theme, string? Description, string? GeographicArea,
    [Required] DraftStopChange?[] Stops, ParticipationInput? Participation = null);

/// <summary>
/// The input for replacing a draft itinerary's stop selection.
/// </summary>
/// <param name="StopIds">The catalog stop identifiers to use, in visit order.</param>
public sealed record UpdateDraftStops([Required] Guid[] StopIds);

/// <summary>
/// A proposed stop sequence for a published itinerary.
/// </summary>
public sealed record RevisePublishedItinerary([Required] DraftStopChange?[] Stops, ParticipationInput? Participation = null,
    ItineraryFields? Fields = null);

/// <summary>
/// The input for an itinerary's economic-stop participation.
/// </summary>
/// <param name="AcceptsEconomicStops">Whether the itinerary accepts stops that charge a fee.</param>
public sealed record ParticipationInput([Required] bool? AcceptsEconomicStops);

/// <summary>
/// A summary of an itinerary for list views.
/// </summary>
/// <param name="Id">The itinerary identifier.</param>
/// <param name="Title">The itinerary title.</param>
/// <param name="Status">The itinerary status.</param>
public sealed record ItinerarySummary(Guid Id, string Title, ItineraryStatus Status);

/// <summary>
/// An itinerary with its stops and the segments between them.
/// </summary>
/// <param name="Id">The itinerary identifier.</param>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme, or <see langword="null"/> when unset.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers, or <see langword="null"/> when unset.</param>
/// <param name="Status">The itinerary status.</param>
/// <param name="Stops">The itinerary's stops in visit order.</param>
/// <param name="Segments">The segments between consecutive stops.</param>
/// <param name="AcceptsEconomicStops">Whether the itinerary accepts stops that charge a fee.</param>
/// <param name="Variants">Approved optional stops for the public route.</param>
/// <param name="Proposals">Proposal history, included only in the owning editor's view.</param>
public sealed record ItineraryDetail(
    Guid Id, string Title, ItineraryTheme? Theme, string Description, string? GeographicArea,
    ItineraryStatus Status, IReadOnlyList<Stop> Stops, IReadOnlyList<Segment> Segments,
    bool AcceptsEconomicStops, IReadOnlyList<EconomicStopVariant> Variants,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EconomicStopProposal>? Proposals = null);
