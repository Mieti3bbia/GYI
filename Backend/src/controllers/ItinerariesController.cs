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
public sealed class ItinerariesController(Coordinator coordinator, EconomicStopsService proposals, SecurityManager security) : ControllerBase
{
    /// <summary>
    /// Creates a pending draft itinerary for the acting editor.
    /// </summary>
    /// <param name="input">The itinerary details and stop selection.</param>
    /// <returns>201 with the new summary, 409 when the title is taken, or 400 when the input is invalid.</returns>
    [HttpPost]
    public async Task<ActionResult<ItinerarySummary>> Create(CreateDraft input, CancellationToken ct)
    {
        ValidateItinerary(input.Title, input.Theme, input.Description, input.GeographicArea);
        if (input.Stops is not null && input.StopIds is not null)
            ModelState.AddModelError("stops", "Invia una sola selezione di tappe.");
        var stops = input.Stops ?? (input.StopIds ?? []).Select(id => new DraftStopChange(id, null)).ToArray();
        ValidateSelection(stops);
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            var itinerary = await coordinator.CreateItineraryAsync(
                ToChanges(input.Title, input.Theme, input.Description, input.GeographicArea, stops, input.Participation), ct);
            if (itinerary is null)
            {
                return TitleConflict();
            }
            return CreatedAtAction(nameof(Detail), new { id = itinerary.Id },
                new ItinerarySummary(itinerary.Id, itinerary.Title, itinerary.Status));
        }
        catch (StopSelectionException exception)
        {
            return InvalidStops(exception.Message);
        }
    }

    /// <summary>
    /// Returns the acting editor's pending and confirmed itineraries.
    /// </summary>
    [HttpGet("mine")]
    public async Task<ActionResult<IReadOnlyList<ItinerarySummary>>> Mine(CancellationToken ct)
    {
        var itineraries = await coordinator.GetItinerariesAsync(ct);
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
        var itinerary = await coordinator.RetrieveItineraryAsync(id, ct);
        if (itinerary is null) return NotFound();
        var editorProposals = await proposals.GetForEditorAsync(security.AuthorizeEditor(), id, ct);
        return editorProposals is null ? NotFound() : ItineraryResponse(itinerary, editorProposals: editorProposals);
    }

    /// <summary>
    /// Permanently deletes a draft or published itinerary owned by the acting editor.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        await coordinator.DeleteItineraryAsync(id, ct) switch
        {
            ItineraryWriteResult.Saved => NoContent(),
            ItineraryWriteResult.HasDependencies => Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "L’itinerario è collegato a dati ancora in uso e non può essere eliminato."),
            _ => NotFound()
        };

    /// <summary>
    /// Returns every confirmed itinerary for anonymous access.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("public")]
    public async Task<ActionResult<IReadOnlyList<ItinerarySummary>>> Public(CancellationToken ct)
    {
        var itineraries = await coordinator.GetPublicItinerariesAsync(ct);
        return Ok(itineraries.Select(item => new ItinerarySummary(item.Id, item.Title, item.Status)));
    }

    /// <summary>
    /// Returns one confirmed itinerary for anonymous access.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <returns>The itinerary detail, or 404 when it is missing or not confirmed.</returns>
    [AllowAnonymous]
    [HttpGet("public/{id:guid}")]
    public async Task<ActionResult<ItineraryDetail>> PublicDetail(Guid id, CancellationToken ct)
    {
        var itinerary = await coordinator.RetrievePublicItineraryAsync(id, ct);
        if (itinerary is null) return NotFound();
        return ItineraryResponse(itinerary, await proposals.GetPublicVariantsAsync(id, ct));
    }

    /// <summary>
    /// Updates the details and stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <returns>204 on success, 409 when the title is taken, or 404 when it is missing or not owned.</returns>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateDraft input, CancellationToken ct)
    {
        ValidateItinerary(input.Title, input.Theme, input.Description, input.GeographicArea);
        ValidateSelection(input.Stops);
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        try
        {
            var changes = ToChanges(input.Title, input.Theme, input.Description, input.GeographicArea, input.Stops, input.Participation);
            return await coordinator.UpdateItineraryAsync(id, changes, ct) switch
            {
                ItineraryWriteResult.Saved => NoContent(),
                ItineraryWriteResult.TitleConflict => TitleConflict(),
                _ => NotFound()
            };
        }
        catch (StopSelectionException exception)
        {
            return InvalidStops(exception.Message);
        }
    }

    /// <summary>
    /// Updates a published itinerary and returns it to draft if the details or route change.
    /// </summary>
    [HttpPut("{id:guid}/revision")]
    public async Task<IActionResult> ProposeRevision(Guid id, RevisePublishedItinerary input, CancellationToken ct)
    {
        ValidateSelection(input.Stops);
        if (input.Fields is { } fields)
            ValidateItinerary(fields.Title, fields.Theme, fields.Description, fields.GeographicArea);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        try
        {
            var stops = input.Stops.Select(stop => stop!).ToArray();
            return await coordinator.ProposeRevisionAsync(id, stops, input.Fields, input.Participation?.AcceptsEconomicStops, ct) switch
            {
                ItineraryWriteResult.Saved => NoContent(),
                ItineraryWriteResult.TitleConflict => TitleConflict(),
                ItineraryWriteResult.NotPublished => Problem(statusCode: StatusCodes.Status409Conflict,
                    detail: "L’itinerario non è più pubblicato. Aggiorna l’elenco degli itinerari."),
                ItineraryWriteResult.InvalidRevision => InvalidStops(
                    "Modifica i dati dell’itinerario o l’elenco delle tappe."),
                _ => NotFound()
            };
        }
        catch (StopSelectionException exception)
        {
            return InvalidStops(exception.Message);
        }
    }

    /// <summary>
    /// Publishes a draft itinerary owned by the acting editor.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <returns>204 on success, 409 when the itinerary is incomplete or has unavailable stops,
    /// or 404 when it is missing or not owned.</returns>
    [HttpPut("{id:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid id, CancellationToken ct) =>
        await coordinator.ConfirmItineraryAsync(id, ct) switch
        {
            ItineraryWriteResult.Saved => NoContent(),
            ItineraryWriteResult.IncompleteItinerary or ItineraryWriteResult.UnavailableStops =>
                Problem(statusCode: StatusCodes.Status409Conflict,
                    detail: "Per pubblicare servono titolo, tema, descrizione e almeno due tappe fisse valide e distinte."),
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
        await coordinator.UpdateParticipationAsync(id, input.AcceptsEconomicStops!.Value, ct)
            ? NoContent() : NotFound();

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <param name="input">The catalog stop identifiers in visit order.</param>
    /// <returns>204 on success, 400 when the selection is invalid, or 404 when it is missing or not owned.</returns>
    [HttpPut("{id:guid}/stops")]
    public async Task<IActionResult> UpdateStops(Guid id, UpdateDraftStops input, CancellationToken ct)
    {
        ValidateMinimumStops(input.StopIds.Length);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        try
        {
            return await coordinator.UpdateItineraryStopsAsync(id, input.StopIds, ct) ? NoContent() : NotFound();
        }
        catch (StopSelectionException exception)
        {
            return InvalidStops(exception.Message);
        }
    }

    private ActionResult InvalidStops(string message)
    {
        ModelState.AddModelError("stopIds", message);
        return ValidationProblem(ModelState);
    }

    private static ItineraryDetail ItineraryResponse(Itinerary itinerary,
        IReadOnlyList<EconomicStopVariant>? variants = null, IReadOnlyList<EconomicStopProposal>? editorProposals = null) =>
        new(itinerary.Id, itinerary.Title, itinerary.Theme, itinerary.Description, itinerary.GeographicArea,
            itinerary.Status, itinerary.Stops, itinerary.GetSegments(), itinerary.AcceptsEconomicStops, variants ?? [], editorProposals);

    private ActionResult TitleConflict()
    {
        ModelState.AddModelError("title", "Esiste già un itinerario con questo titolo.");
        return ValidationProblem(statusCode: StatusCodes.Status409Conflict, modelStateDictionary: ModelState);
    }

    private void ValidateItinerary(string? title, string? theme, string? description, string? geographicArea)
    {
        StopInputValidation.ValidateText(ModelState, "title", title);
        StopInputValidation.ValidateText(ModelState, "theme", theme);
        StopInputValidation.ValidateText(ModelState, "description", description);
        StopInputValidation.ValidateText(ModelState, "geographicArea", geographicArea);
    }

    private void ValidateSelection(DraftStopChange?[] stops)
    {
        ValidateMinimumStops(stops.Length);
        for (var index = 0; index < stops.Length; index++)
        {
            var stop = stops[index];
            var field = $"stops[{index}]";
            if (stop is null || (stop.StopId is null && stop.Details is null))
                ModelState.AddModelError(field, "Seleziona una tappa o inserisci i suoi dati.");
            else if (stop.Details is { } details)
                StopInputValidation.Validate(ModelState, details, field + ".");
        }
    }

    private void ValidateMinimumStops(int count)
    {
        if (count < 2) ModelState.AddModelError("stopIds", "Aggiungi almeno due tappe fisse distinte.");
    }

    private static DraftChanges ToChanges(string? title, string? theme, string? description, string? area,
        DraftStopChange?[] stops, ParticipationInput? participation) =>
        new(title!, theme!, description!, area!, stops.Select(stop => stop!).ToArray(), participation?.AcceptsEconomicStops);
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
/// <param name="Participation">Optional participation settings for publication.</param>
public sealed record CreateDraft(string? Title, string? Theme, string? Description, string? GeographicArea,
    Guid[]? StopIds, DraftStopChange?[]? Stops, ParticipationInput? Participation = null);

/// <summary>
/// The input for updating a draft itinerary's details and stop selection.
/// </summary>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers.</param>
/// <param name="Stops">The stop selections in visit order.</param>
/// <param name="Participation">Optional participation settings for publication.</param>
public sealed record UpdateDraft(string? Title, string? Theme, string? Description, string? GeographicArea,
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
    Guid Id, string Title, string? Theme, string Description, string? GeographicArea,
    ItineraryStatus Status, IReadOnlyList<Stop> Stops, IReadOnlyList<Segment> Segments,
    bool AcceptsEconomicStops, IReadOnlyList<EconomicStopVariant> Variants,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EconomicStopProposal>? Proposals = null);
