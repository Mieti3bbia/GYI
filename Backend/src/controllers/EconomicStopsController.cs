using FYI.Application;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace FYI.Controllers;

/// <summary>Exposes operator proposals and notifications together with the owner's moderation actions.</summary>
/// <param name="security">Resolves the authenticated operator or editor for each action.</param>
/// <param name="proposals">Persists proposals and enforces ownership of itinerary and operator data.</param>
[ApiController]
[Route("api/economic-stops")]
public sealed class EconomicStopsController(SecurityManager security, IEconomicStopStore proposals) : ControllerBase
{
    /// <summary>Lists the confirmed itineraries currently eligible to receive a proposal.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("open")]
    public async Task<IActionResult> Open(CancellationToken ct) => Ok(await proposals.GetOpenItinerariesAsync(ct));

    /// <summary>Previews matching routes without changing the saved activity area.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("opportunities")]
    public async Task<IActionResult> Opportunities([FromQuery] ActivityAreaInput input, CancellationToken ct) =>
        Ok(await proposals.FindOpportunitiesAsync(input.ToArea(), ct));

    /// <summary>Assigns the current operator's radius for future opening notices.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("activity-area")]
    public async Task<IActionResult> SaveArea(ActivityAreaInput input, CancellationToken ct)
    {
        await proposals.SetActivityAreaAsync(security.AuthorizeOperator(), input.ToArea(), ct);
        return NoContent();
    }

    /// <summary>Disables radius matching without affecting CAPs or stored messages.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpDelete("activity-area")]
    public async Task<IActionResult> ClearArea(CancellationToken ct)
    {
        await proposals.SetActivityAreaAsync(security.AuthorizeOperator(), null, ct);
        return NoContent();
    }

    /// <summary>Lists the acting operator's proposals, ordered by most recent change.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken ct) =>
        Ok(await proposals.GetByOperatorAsync(security.AuthorizeOperator(), ct));

    /// <summary>Returns the current and archived versions of a proposal owned by the operator.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("mine/{proposalId:guid}/history")]
    public async Task<IActionResult> History(Guid proposalId, CancellationToken ct)
    {
        var history = await proposals.GetHistoryAsync(security.AuthorizeOperator(), proposalId, ct);
        return history is null ? NotFound() : Ok(history);
    }

    /// <summary>Validates an operator's replacement details and returns a saved proposal to pending.</summary>
    /// <remarks>The request carries the revision the operator edited so concurrent changes can return HTTP 409.</remarks>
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

    /// <summary>Withdraws an owned experience while preserving its prior states in history.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpDelete("mine/{proposalId:guid}")]
    public async Task<IActionResult> Withdraw(Guid proposalId, CancellationToken ct) =>
        await proposals.WithdrawAsync(security.AuthorizeOperator(), proposalId, ct) switch
        {
            ProposalWriteResult.Saved => NoContent(),
            ProposalWriteResult.Changed => Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "La proposta è già stata rimossa dall’itinerario."),
            _ => NotFound()
        };

    /// <summary>Returns the operator's activity CAPs, delivery preference, and messages.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("notifications")]
    public async Task<IActionResult> Inbox(CancellationToken ct) =>
        Ok(await proposals.GetInboxAsync(security.AuthorizeOperator(), ct));

    /// <summary>Adds a validated postal code on PUT and removes it on DELETE for the current operator.</summary>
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

    /// <summary>Marks a message in the current operator's inbox as read.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("notifications/{id:guid}/read")]
    public async Task<IActionResult> ReadNotification(Guid id, CancellationToken ct) =>
        await proposals.ReadNotificationAsync(security.AuthorizeOperator(), id, ct) ? NoContent() : NotFound();

    /// <summary>Updates the current operator's preference for new opportunity notices.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("notifications/settings")]
    public async Task<IActionResult> UpdateNotificationSettings(NotificationSettingsInput input, CancellationToken ct) =>
        await proposals.SetNotificationsEnabledAsync(security.AuthorizeOperator(), input.NotificationsEnabled!.Value, ct)
            ? NoContent() : NotFound();

    /// <summary>Creates a pending experience on an eligible itinerary segment and returns its proposal ID.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPost]
    public Task<IActionResult> Submit(ProposeEconomicStop input, CancellationToken ct) => CreateProposal(input, null, ct);

    /// <summary>Submits an owned rejected experience again as a separate proposal for review.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPost("mine/{proposalId:guid}/resubmit")]
    public Task<IActionResult> Resubmit(Guid proposalId, ProposeEconomicStop input, CancellationToken ct) =>
        CreateProposal(input, proposalId, ct);

    private async Task<IActionResult> CreateProposal(ProposeEconomicStop input, Guid? sourceId, CancellationToken ct)
    {
        if (input.Revision.HasValue)
            ModelState.AddModelError("revision", "Per aggiornare una proposta esistente usa Modifica dalla lista delle proposte.");
        var submission = ReadInput(input);
        if (submission is null) return ValidationProblem(ModelState);

        var actor = security.AuthorizeOperator();
        var (result, id) = sourceId is { } source
            ? await proposals.ResubmitAsync(actor, source, submission, ct)
            : await proposals.SubmitAsync(actor, submission, ct);
        return result switch
        {
            ProposalWriteResult.Saved => StatusCode(StatusCodes.Status201Created, new { id, status = "pending" }),
            ProposalWriteResult.InvalidSegment => InvalidSegment(),
            ProposalWriteResult.Closed => Closed(),
            ProposalWriteResult.NotRejected => Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Puoi riproporre solo una proposta rifiutata."),
            ProposalWriteResult.AlreadyResubmitted => Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "La proposta è già stata riproposta. Puoi reinviarla quando il nuovo invio viene rifiutato."),
            ProposalWriteResult.NotFound when sourceId.HasValue => Problem(statusCode: StatusCodes.Status404NotFound,
                detail: "Proposta originale non trovata per questo itinerario."),
            _ => NotFound()
        };
    }

    /// <summary>Lists proposals for an itinerary owned by the acting editor.</summary>
    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpGet("itinerary/{id:guid}")]
    public async Task<IActionResult> ForEditor(Guid id, CancellationToken ct)
    {
        var list = await proposals.GetForEditorAsync(security.AuthorizeEditor(), id, ct);
        return list is null ? NotFound() : Ok(list);
    }

    /// <summary>Reviews the specified version and requires a message when the editor rejects it.</summary>
    /// <remarks>A missing version refers to the first revision for compatibility with the original request shape.</remarks>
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

    /// <summary>Removes an approved choice from an owned itinerary and retains its moderation history.</summary>
    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpDelete("itinerary/{id:guid}/{proposalId:guid}")]
    public async Task<IActionResult> Remove(Guid id, Guid proposalId, CancellationToken ct) =>
        await proposals.RemoveAsync(security.AuthorizeEditor(), id, proposalId, ct) ? NoContent() : NotFound();

    /// <summary>Collects request field errors and builds a normalized experience for persistence when valid.</summary>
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

/// <summary>The HTTP payload for proposing or revising an experience on an itinerary segment.</summary>
/// <param name="ItineraryId">The target itinerary.</param>
/// <param name="DepartureStopId">The first fixed stop of the directed segment.</param>
/// <param name="ArrivalStopId">The next fixed stop in visit order.</param>
/// <param name="Name">The experience name.</param>
/// <param name="Description">The description the editor reviews and visitors can read.</param>
/// <param name="Latitude">The experience location's latitude.</param>
/// <param name="Longitude">The experience location's longitude.</param>
/// <param name="Price">The price per person in euros. Zero represents a free experience.</param>
/// <param name="Revision">The version read by the operator, required when editing an existing proposal.</param>
public sealed record ProposeEconomicStop(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId,
    string? Name, string? Description, decimal? Latitude, decimal? Longitude, decimal? Price,
    [Range(1, int.MaxValue)] int? Revision = null);

/// <summary>The editorial decision on a specific economic stop revision.</summary>
/// <param name="Approve">True for approval and false for rejection.</param>
/// <param name="Reason">The required operator-facing message for a rejection.</param>
/// <param name="Revision">The version being reviewed. Omission selects version one.</param>
public sealed record ReviewEconomicStop([Required] bool? Approve, string? Reason,
    [Range(1, int.MaxValue)] int? Revision = null);
/// <summary>The operator's delivery preference for opportunity notifications.</summary>
/// <param name="NotificationsEnabled">Whether future matching itinerary openings generate a notice.</param>
public sealed record NotificationSettingsInput([Required] bool? NotificationsEnabled);

/// <summary>Required coordinates and a positive, finite radius for searches and notifications.</summary>
public sealed record ActivityAreaInput(
    [Required, Range(-90d, 90d)] double? Latitude,
    [Required, Range(-180d, 180d)] double? Longitude,
    [Required, Range(0d, double.MaxValue, MinimumIsExclusive = true)] double? RadiusKm)
{
    public ActivityArea ToArea() => new(Latitude!.Value, Longitude!.Value, RadiusKm!.Value);
}
