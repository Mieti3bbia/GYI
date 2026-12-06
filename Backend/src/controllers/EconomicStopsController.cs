using FYI.Application;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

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
    [HttpGet("mine/{proposalId:guid}/history")]
    public async Task<IActionResult> History(Guid proposalId, CancellationToken ct)
    {
        var history = await proposals.GetHistoryAsync(security.AuthorizeOperator(), proposalId, ct);
        return history is null ? NotFound() : Ok(history);
    }

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("mine/{proposalId:guid}")]
    public async Task<IActionResult> Revise(Guid proposalId, ProposeEconomicStop input, CancellationToken ct)
    {
        if (input.Revision is null) ModelState.AddModelError("revision", "Indica la versione della proposta.");
        var change = ReadInput(input);
        if (change is null) return ValidationProblem(ModelState);

        return await proposals.ReviseAsync(security.AuthorizeOperator(), proposalId, input.Revision!.Value, change, ct) switch
        {
            ProposalWriteResult.Saved => NoContent(),
            ProposalWriteResult.InvalidSegment => InvalidSegment(),
            ProposalWriteResult.Changed => Changed(),
            ProposalWriteResult.Unchanged => Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Modifica almeno un dato della proposta."),
            _ => NotFound()
        };
    }

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpDelete("mine/{proposalId:guid}")]
    public async Task<IActionResult> Withdraw(Guid proposalId, CancellationToken ct) =>
        await proposals.WithdrawAsync(security.AuthorizeOperator(), proposalId, ct) ? NoContent() : NotFound();

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("notifications")]
    public async Task<IActionResult> Inbox(CancellationToken ct) =>
        Ok(await proposals.GetInboxAsync(security.AuthorizeOperator(), ct));

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("activity-caps/{cap}")]
    [HttpDelete("activity-caps/{cap}")]
    public async Task<IActionResult> ChangeActivityCap(string cap, CancellationToken ct)
    {
        if (!StopInputValidation.IsValidCap(cap))
        {
            ModelState.AddModelError("cap", "Inserisci un CAP valido di cinque cifre.");
            return ValidationProblem(ModelState);
        }
        await proposals.SetActivityCapAsync(security.AuthorizeOperator(), int.Parse(cap, CultureInfo.InvariantCulture),
            HttpMethods.IsPut(Request.Method), ct);
        return NoContent();
    }

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("notifications/{id:guid}/read")]
    public async Task<IActionResult> ReadNotification(Guid id, CancellationToken ct) =>
        await proposals.ReadNotificationAsync(security.AuthorizeOperator(), id, ct) ? NoContent() : NotFound();

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("notifications/settings")]
    public async Task<IActionResult> UpdateNotificationSettings(NotificationSettingsInput input, CancellationToken ct) =>
        await proposals.SetNotificationsEnabledAsync(security.AuthorizeOperator(), input.NotificationsEnabled!.Value, ct)
            ? NoContent() : NotFound();

    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPost]
    public async Task<IActionResult> Submit(ProposeEconomicStop input, CancellationToken ct)
    {
        var submission = ReadInput(input);
        if (submission is null) return ValidationProblem(ModelState);

        var (result, id) = await proposals.SubmitAsync(security.AuthorizeOperator(), submission, ct);
        return result switch
        {
            ProposalWriteResult.Saved => StatusCode(StatusCodes.Status201Created, new { id, status = "pending" }),
            ProposalWriteResult.InvalidSegment => InvalidSegment(),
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
    public async Task<IActionResult> Review(Guid id, Guid proposalId, ReviewEconomicStop input, CancellationToken ct)
    {
        var approve = input.Approve!.Value;
        if (!approve)
        {
            StopInputValidation.ValidateText(ModelState, "reason", input.Reason);
            if (!ModelState.IsValid) return ValidationProblem(ModelState);
        }

        return await proposals.ReviewAsync(security.AuthorizeEditor(), id, proposalId, input.Revision ?? 1, approve,
            approve ? null : input.Reason!.Trim(), ct) switch
        {
            ProposalWriteResult.Saved => NoContent(),
            ProposalWriteResult.Closed => Closed(),
            ProposalWriteResult.Changed => Changed(),
            _ => NotFound()
        };
    }

    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpDelete("itinerary/{id:guid}/{proposalId:guid}")]
    public async Task<IActionResult> Remove(Guid id, Guid proposalId, CancellationToken ct) =>
        await proposals.RemoveAsync(security.AuthorizeEditor(), id, proposalId, ct) ? NoContent() : NotFound();

    private EconomicStopInput? ReadInput(ProposeEconomicStop input)
    {
        StopInputValidation.ValidateText(ModelState, "name", input.Name);
        StopInputValidation.ValidateText(ModelState, "description", input.Description);
        StopInputValidation.ValidateCoordinate(ModelState, "latitude", input.Latitude, 90, "latitudine");
        StopInputValidation.ValidateCoordinate(ModelState, "longitude", input.Longitude, 180, "longitudine");
        if (input.Price is not { } price || price < 0 || price > 9999999.99m || decimal.Round(price, 2) != price)
            ModelState.AddModelError("price", "Inserisci un prezzo da 0 a 9.999.999,99 € con al massimo due decimali.");
        if (input.ItineraryId == Guid.Empty)
            ModelState.AddModelError("itineraryId", "Scegli un itinerario.");
        if (input.DepartureStopId == Guid.Empty || input.ArrivalStopId == Guid.Empty || input.DepartureStopId == input.ArrivalStopId)
            ModelState.AddModelError("segment", "Scegli un segmento del percorso.");

        return ModelState.IsValid ? new(input.ItineraryId, input.DepartureStopId, input.ArrivalStopId,
            input.Name!.Trim(), input.Description!.Trim(), input.Latitude!.Value, input.Longitude!.Value,
            input.Price!.Value) : null;
    }

    private IActionResult InvalidSegment()
    {
        ModelState.AddModelError("segment", "Il segmento selezionato non fa parte dell’itinerario.");
        return ValidationProblem(ModelState);
    }

    private ObjectResult Changed() => Problem(statusCode: StatusCodes.Status409Conflict,
        detail: "La proposta è cambiata. Aggiorna l’elenco e riprova.");

    private ObjectResult Closed() => Problem(statusCode: StatusCodes.Status409Conflict,
        detail: "La partecipazione a questo itinerario è chiusa.");
}

public sealed record ProposeEconomicStop(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId,
    string? Name, string? Description, decimal? Latitude, decimal? Longitude, decimal? Price,
    [Range(1, int.MaxValue)] int? Revision = null);

public sealed record ReviewEconomicStop([Required] bool? Approve, string? Reason,
    [Range(1, int.MaxValue)] int? Revision = null);
public sealed record NotificationSettingsInput([Required] bool? NotificationsEnabled);
