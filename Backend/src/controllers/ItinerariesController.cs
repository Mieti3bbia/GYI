using FYI.Application;
using FYI.Managers.Database;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FYI.Controllers;

/// <summary>
/// Manages the acting editor's itineraries and exposes confirmed ones publicly.
/// </summary>
[ApiController]
[Authorize(Roles = SecurityManager.EditorRole)]
[Route("api/itineraries")]
public sealed class ItinerariesController(IItineraryStore database, IEconomicStopStore proposals,
    SecurityManager security) : ControllerBase
{
    /// <summary>
    /// Searches confirmed itineraries anonymously, combining words with an optional theme.
    /// </summary>
    [AllowAnonymous]
    [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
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
    [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
    [HttpGet("public/{id:guid}")]
    public async Task<ActionResult<ItineraryDetail>> PublicDetail(Guid id, CancellationToken ct)
    {
        var itinerary = await database.GetItineraryAsync(null, id, ct);
        if (itinerary is null) return NotFound();
        return ItineraryDetail.ForVisitor(itinerary, await proposals.GetPublicVariantsAsync(id, ct));
    }

    /// <summary>
    /// Returns the acting editor's drafts, publications and withdrawn routes.
    /// </summary>
    [HttpGet("mine")]
    public async Task<ActionResult<IReadOnlyList<ItinerarySummary>>> Mine(CancellationToken ct)
    {
        var itineraries = await database.GetItinerariesAsync(security.AuthorizeEditor(), ct);
        return Ok(itineraries.Select(item => new ItinerarySummary(item.Id, item.Title, item.Status)));
    }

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
        return editorProposals is null ? NotFound() : ItineraryDetail.ForEditor(itinerary, editorProposals);
    }

    /// <summary>
    /// Creates a pending draft, optionally from an itinerary owned by the acting editor.
    /// </summary>
    /// <param name="input">The itinerary details and stop selection.</param>
    /// <returns>201 with the new summary, 404 when the source is inaccessible, 409 for a duplicate itinerary, or 400 for invalid input.</returns>
    [HttpPost]
    public async Task<ActionResult<ItinerarySummary>> Create(CreateDraft input, CancellationToken ct)
    {
        var fields = ItineraryInputValidation.ReadFields(ModelState, input.Title, input.Theme,
            input.Description, input.GeographicArea);
        var stops = ItineraryInputValidation.ReadSelection(ModelState, input.Stops, input.StopIds);
        if (fields is null || !ModelState.IsValid) return ValidationProblem(ModelState);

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
    /// Corrects a draft or withdrawn route without changing its publication status.
    /// </summary>
    /// <returns>204 on success, 409 for a duplicate itinerary, or 404 when it is missing or not owned.</returns>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateDraft input, CancellationToken ct)
    {
        ItineraryInputValidation.ValidatePrivateUpdate(ModelState, input);
        var fields = ItineraryInputValidation.ReadFields(ModelState, input.Title, input.Theme,
            input.Description, input.GeographicArea);
        var stops = ItineraryInputValidation.ReadSelection(ModelState, input.Stops);
        if (fields is null || !ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await database.UpdatePrivateAsync(security.AuthorizeEditor(), id, input.ExpectedStatus,
            stops, fields, input.Participation?.AcceptsEconomicStops, ct);
        return WriteResponse(result);
    }

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <param name="input">The catalog stop identifiers in visit order.</param>
    /// <returns>204 on success, 400 for an invalid selection, 404 when missing or not owned, or 409 for a duplicate itinerary.</returns>
    [HttpPut("{id:guid}/stops")]
    public async Task<IActionResult> UpdateStops(Guid id, UpdateDraftStops input, CancellationToken ct)
    {
        var stops = ItineraryInputValidation.ReadSelection(ModelState, null, input.StopIds);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await database.UpdatePrivateAsync(security.AuthorizeEditor(), id, ItineraryStatus.Pending,
            stops, fields: null, acceptsEconomicStops: null, ct);
        return WriteResponse(result);
    }

    /// <summary>
    /// Updates a published itinerary and returns it to draft if the details or route change.
    /// </summary>
    [HttpPut("{id:guid}/revision")]
    public async Task<IActionResult> ProposeRevision(Guid id, RevisePublishedItinerary input, CancellationToken ct)
    {
        var stops = ItineraryInputValidation.ReadSelection(ModelState, input.Stops);
        var fields = input.Fields is { } changes
            ? ItineraryInputValidation.ReadFields(ModelState, changes.Title, changes.Theme,
                changes.Description, changes.GeographicArea)
            : null;
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await database.ProposeRevisionAsync(security.AuthorizeEditor(), id,
            stops, fields, input.Participation?.AcceptsEconomicStops, ct);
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
        PublicationResponse(await database.ConfirmItineraryAsync(security.AuthorizeEditor(), id, ct));

    /// <summary>Withdraws an owned publication and closes participation, retaining its route and proposals.</summary>
    [HttpPut("{id:guid}/withdraw")]
    public async Task<IActionResult> Withdraw(Guid id, CancellationToken ct) =>
        WriteResponse(await database.WithdrawItineraryAsync(security.AuthorizeEditor(), id, ct));

    /// <summary>Restores a withdrawn route to the public catalog after the same checks as a draft.</summary>
    [HttpPut("{id:guid}/republish")]
    public async Task<IActionResult> Republish(Guid id, CancellationToken ct) =>
        PublicationResponse(await database.RepublishItineraryAsync(security.AuthorizeEditor(), id, ct));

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

    /// <summary>Enables or disables visitor ranking on a specific leg of an owned itinerary.</summary>
    [HttpPut("{id:guid}/segments/{departureStopId:guid}/{arrivalStopId:guid}/ranking")]
    public async Task<IActionResult> SetRanking(Guid id, Guid departureStopId, Guid arrivalStopId,
        SegmentRankingInput input, CancellationToken ct) =>
        WriteResponse(await database.SetRankingAsync(security.AuthorizeEditor(), id, departureStopId,
            arrivalStopId, input.Enabled!.Value, ct));

    /// <summary>
    /// Permanently deletes an itinerary owned by the acting editor.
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

    private IActionResult PublicationResponse(ItineraryWriteResult result) => result switch
    {
        ItineraryWriteResult.NotWithdrawn => Problem(statusCode: StatusCodes.Status409Conflict,
            detail: "Puoi ripubblicare solo un itinerario ritirato. Aggiorna l’elenco degli itinerari."),
        ItineraryWriteResult.IncompleteItinerary or ItineraryWriteResult.UnavailableStops =>
            Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Per pubblicare servono titolo, tema, descrizione e almeno due tappe fisse valide e distinte."),
        ItineraryWriteResult.DuplicateItinerary => Problem(statusCode: StatusCodes.Status409Conflict,
            detail: "Esiste già un itinerario pubblicato con questo titolo di origine e le stesse tappe nello stesso ordine. " +
                "Cambia il titolo o il percorso prima di confermare."),
        _ => WriteResponse(result)
    };

    private ActionResult WriteResponse(ItineraryWriteResult result) => result switch
    {
        ItineraryWriteResult.Saved => NoContent(),
        ItineraryWriteResult.DuplicateItinerary => Problem(statusCode: StatusCodes.Status409Conflict,
            detail: "Esiste già un itinerario con lo stesso titolo e le stesse tappe nello stesso ordine."),
        ItineraryWriteResult.UnavailableStops => InvalidStops("Una o più tappe fisse non sono disponibili."),
        ItineraryWriteResult.DuplicateStops => InvalidStops("Scegli tappe fisse distinte."),
        ItineraryWriteResult.IncompleteItinerary => InvalidStops(ItineraryInputValidation.MinimumStopsMessage),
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
}
