using GYI.Application;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using GYI.Managers.Database;
using System.ComponentModel.DataAnnotations;

namespace GYI.Controllers;

/// <summary>
/// Manages draft and confirmed itineraries for the acting editor, and exposes confirmed ones publicly.
/// </summary>
[ApiController]
[Authorize(Roles = SecurityManager.EditorRole)]
[Route("api/itineraries")]
public sealed class ItinerariesController(Coordinator coordinator) : ControllerBase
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
                ToChanges(input.Title, input.Theme, input.Description, input.GeographicArea, stops), ct);
            if (itinerary is null)
            {
                return TitleConflict();
            }
            return CreatedAtAction(nameof(Detail), new { id = itinerary.Id },
                new ItinerarySummary(itinerary.Id, itinerary.Title, itinerary.Status));
        }
        catch (StopSelectionException exception)
        {
            return InvalidStops(exception);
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
    public async Task<ActionResult<ItineraryDetail>> Detail(Guid id, CancellationToken ct) =>
        ItineraryResponse(await coordinator.RetrieveItineraryAsync(id, ct));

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
    /// Finds published itineraries open to economic participation near a geographic position.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("opportunities")]
    public async Task<ActionResult<IReadOnlyList<ItineraryOpportunity>>> Opportunities(
        [FromQuery] OpportunitySearchInput input, CancellationToken ct)
    {
        var opportunities = await coordinator.FindOpportunitiesAsync(
            input.Latitude!.Value, input.Longitude!.Value, input.RadiusKm!.Value, ct);
        return Ok(opportunities);
    }

    /// <summary>
    /// Returns one confirmed itinerary for anonymous access.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <returns>The itinerary detail, or 404 when it is missing or not confirmed.</returns>
    [AllowAnonymous]
    [HttpGet("public/{id:guid}")]
    public async Task<ActionResult<ItineraryDetail>> PublicDetail(Guid id, CancellationToken ct) =>
        ItineraryResponse(await coordinator.RetrievePublicItineraryAsync(id, ct));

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
            var changes = ToChanges(input.Title, input.Theme, input.Description, input.GeographicArea, input.Stops);
            return await coordinator.UpdateItineraryAsync(id, changes, ct) switch
            {
                ItineraryWriteResult.Saved => NoContent(),
                ItineraryWriteResult.TitleConflict => TitleConflict(),
                _ => NotFound()
            };
        }
        catch (StopSelectionException exception)
        {
            return InvalidStops(exception);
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
    /// Sets whether a confirmed itinerary accepts economic stops, and its average trip price.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <param name="input">The participation values.</param>
    /// <returns>204 on success, 400 when the price is invalid, or 404 when it is missing or not owned.</returns>
    [HttpPut("{id:guid}/participation")]
    public async Task<IActionResult> UpdateParticipation(Guid id, ParticipationInput input, CancellationToken ct)
    {
        var accepts = input.AcceptsEconomicStops!.Value;
        var price = accepts ? input.AverageTripPrice : null;
        if (accepts && (price is null || price < 0 || price > 9999999.99m || Math.Round(price.Value, 2) != price.Value))
        {
            ModelState.AddModelError("averageTripPrice", "Inserisci un prezzo in euro tra 0 e 9.999.999,99 con al massimo due decimali.");
            return ValidationProblem(ModelState);
        }

        return await coordinator.UpdateParticipationAsync(id, accepts, price, ct) ? NoContent() : NotFound();
    }

    /// <summary>
    /// Replaces the stop selection of a draft itinerary owned by the acting editor.
    /// </summary>
    /// <param name="id">The itinerary identifier.</param>
    /// <param name="input">The catalog stop identifiers in visit order.</param>
    /// <returns>204 on success, 400 when the selection is invalid, or 404 when it is missing or not owned.</returns>
    [HttpPut("{id:guid}/stops")]
    public async Task<IActionResult> UpdateStops(Guid id, UpdateDraftStops input, CancellationToken ct)
    {
        try
        {
            return await coordinator.UpdateItineraryStopsAsync(id, input.StopIds, ct) ? NoContent() : NotFound();
        }
        catch (StopSelectionException exception)
        {
            return InvalidStops(exception);
        }
    }

    private ActionResult InvalidStops(StopSelectionException exception)
    {
        ModelState.AddModelError("stopIds", exception.Message);
        return ValidationProblem(ModelState);
    }

    private ActionResult<ItineraryDetail> ItineraryResponse(Itinerary? itinerary) =>
        itinerary is null
            ? NotFound()
            : new ItineraryDetail(
                itinerary.Id, itinerary.Title, itinerary.Theme, itinerary.Description, itinerary.GeographicArea,
                itinerary.Status, itinerary.Stops, itinerary.GetSegments(), itinerary.AcceptsEconomicStops,
                itinerary.AverageTripPrice);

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

    private static DraftChanges ToChanges(string? title, string? theme, string? description, string? area,
        DraftStopChange?[] stops) => new(title!, theme!, description!, area!, stops.Select(stop => stop!).ToArray());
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
public sealed record CreateDraft(string? Title, string? Theme, string? Description, string? GeographicArea,
    Guid[]? StopIds, DraftStopChange?[]? Stops);

/// <summary>
/// The input for updating a draft itinerary's details and stop selection.
/// </summary>
/// <param name="Title">The itinerary title.</param>
/// <param name="Theme">The itinerary theme.</param>
/// <param name="Description">The itinerary description.</param>
/// <param name="GeographicArea">The geographic area the itinerary covers.</param>
/// <param name="Stops">The stop selections in visit order.</param>
public sealed record UpdateDraft(string? Title, string? Theme, string? Description, string? GeographicArea,
    [Required] DraftStopChange?[] Stops);

/// <summary>
/// The input for replacing a draft itinerary's stop selection.
/// </summary>
/// <param name="StopIds">The catalog stop identifiers to use, in visit order.</param>
public sealed record UpdateDraftStops([Required] Guid[] StopIds);

/// <summary>
/// The input for an itinerary's economic-stop participation.
/// </summary>
/// <param name="AcceptsEconomicStops">Whether the itinerary accepts stops that charge a fee.</param>
/// <param name="AverageTripPrice">The average trip price in euro, required when economic stops are accepted.</param>
public sealed record ParticipationInput([Required] bool? AcceptsEconomicStops, decimal? AverageTripPrice);

/// <summary>
/// Geographic search parameters for open-participation itinerary opportunities.
/// </summary>
public sealed record OpportunitySearchInput(
    [Required(ErrorMessage = "Inserisci la latitudine.")]
    [Range(-90, 90, ErrorMessage = "La latitudine deve essere compresa tra -90 e 90.")]
    double? Latitude,
    [Required(ErrorMessage = "Inserisci la longitudine.")]
    [Range(-180, 180, ErrorMessage = "La longitudine deve essere compresa tra -180 e 180.")]
    double? Longitude,
    [Required(ErrorMessage = "Inserisci il raggio di ricerca.")]
    [Range(0, 20016, ErrorMessage = "Il raggio deve essere compreso tra 0 e 20.016 km.")]
    double? RadiusKm);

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
/// <param name="AverageTripPrice">The average trip price in euro, or <see langword="null"/> when unset.</param>
public sealed record ItineraryDetail(
    Guid Id, string Title, string? Theme, string Description, string? GeographicArea,
    ItineraryStatus Status, IReadOnlyList<Stop> Stops, IReadOnlyList<Segment> Segments,
    bool AcceptsEconomicStops, decimal? AverageTripPrice);
