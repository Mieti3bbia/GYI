using FYI.Application;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace FYI.Controllers;

[ApiController]
[Route("api/economic-stops")]
public sealed class EconomicStopsController(SecurityManager security, EconomicStopsService proposals) : ControllerBase
{
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("open")]
    public async Task<IActionResult> Open(CancellationToken ct) => Ok(await proposals.GetOpenItinerariesAsync(ct));

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken ct) =>
        Ok(await proposals.GetByOperatorAsync(security.AuthorizeOperator(), ct));

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPost]
    public async Task<IActionResult> Submit(ProposeEconomicStop input, CancellationToken ct)
    {
        StopInputValidation.ValidateText(ModelState, "name", input.Name);
        StopInputValidation.ValidateText(ModelState, "description", input.Description);
        StopInputValidation.ValidateCoordinate(ModelState, "latitude", input.Latitude, 90, "latitudine");
        StopInputValidation.ValidateCoordinate(ModelState, "longitude", input.Longitude, 180, "longitudine");
        if (input.Price is not { } price || price < 0 || price > 9999999.99m || decimal.Round(price, 2) != price)
            ModelState.AddModelError("price", "Inserisci un prezzo da 0 a 9.999.999,99 € con al massimo due decimali.");
        if (input.ItineraryId == Guid.Empty)
            ModelState.AddModelError("itineraryId", "Scegli un itinerario aperto.");
        if (input.DepartureStopId == Guid.Empty || input.ArrivalStopId == Guid.Empty || input.DepartureStopId == input.ArrivalStopId)
            ModelState.AddModelError("segment", "Scegli un segmento del percorso.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var (result, id) = await proposals.SubmitAsync(security.AuthorizeOperator(), new EconomicStopInput(
            input.ItineraryId, input.DepartureStopId, input.ArrivalStopId, input.Name!.Trim(),
            input.Description!.Trim(), input.Latitude!.Value, input.Longitude!.Value, input.Price!.Value), ct);
        if (result == ProposalWriteResult.InvalidSegment)
        {
            ModelState.AddModelError("segment", "Il segmento selezionato non fa parte dell’itinerario.");
            return ValidationProblem(ModelState);
        }
        return result switch
        {
            ProposalWriteResult.Saved => StatusCode(StatusCodes.Status201Created, new { id, status = "pending" }),
            ProposalWriteResult.Closed => Closed(),
            _ => NotFound()
        };
    }

    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpGet("itinerary/{id:guid}")]
    public async Task<IActionResult> ForEditor(Guid id, CancellationToken ct)
    {
        var list = await proposals.GetForEditorAsync(security.AuthorizeEditor(), id, ct);
        return list is null ? NotFound() : Ok(list);
    }

    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpPut("itinerary/{id:guid}/{proposalId:guid}")]
    public async Task<IActionResult> Review(Guid id, Guid proposalId, ReviewEconomicStop input, CancellationToken ct) =>
        await proposals.ReviewAsync(security.AuthorizeEditor(), id, proposalId, input.Approve!.Value, ct) switch
        {
            ProposalWriteResult.Saved => NoContent(),
            ProposalWriteResult.Closed => Closed(),
            ProposalWriteResult.NotPending => Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "La proposta non è più in attesa di approvazione."),
            _ => NotFound()
        };

    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpDelete("itinerary/{id:guid}/{proposalId:guid}")]
    public async Task<IActionResult> Remove(Guid id, Guid proposalId, CancellationToken ct) =>
        await proposals.RemoveAsync(security.AuthorizeEditor(), id, proposalId, ct) ? NoContent() : NotFound();

    private ObjectResult Closed() => Problem(statusCode: StatusCodes.Status409Conflict,
        detail: "La partecipazione a questo itinerario è chiusa.");
}

public sealed record ProposeEconomicStop(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId,
    string? Name, string? Description, decimal? Latitude, decimal? Longitude, decimal? Price);

public sealed record ReviewEconomicStop([Required] bool? Approve);
