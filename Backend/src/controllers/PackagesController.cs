using System.Globalization;
using FYI.Application;
using FYI.Managers.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FYI.Controllers;

/// <summary>Lets operators manage their own packages and itinerary editors review a specific revision.</summary>
[ApiController]
[Route("api/packages")]
public sealed class PackagesController(SecurityManager security, IPackageStore packages) : ControllerBase
{
    /// <summary>Returns the latest submission of each owned package and any separately approved version.</summary>
    [HttpGet("mine")]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public async Task<IActionResult> Mine(CancellationToken ct) =>
        Ok(await packages.MineAsync(security.AuthorizeOperator(), ct));

    /// <summary>Returns the revision history without disclosing packages owned by another operator.</summary>
    [HttpGet("mine/{id:guid}/history")]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public async Task<IActionResult> History(Guid id, CancellationToken ct)
    {
        var versions = await packages.HistoryAsync(security.AuthorizeOperator(), id, ct);
        return versions.Count == 0 ? NotFound() : Ok(versions);
    }

    /// <summary>Submits a new package for review.</summary>
    [HttpPost]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public Task<IActionResult> Create(PackageRequest input, CancellationToken ct) => Save(null, input, ct);

    /// <summary>Submits the next revision while keeping any approved offer available to visitors.</summary>
    [HttpPut("mine/{id:guid}")]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public Task<IActionResult> Update(Guid id, PackageRequest input, CancellationToken ct) => Save(id, input, ct);

    /// <summary>Removes a package from the operator's active list.</summary>
    [HttpDelete("mine/{id:guid}")]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        await packages.DeleteAsync(security.AuthorizeOperator(), id, ct) ? NoContent() : NotFound();

    /// <summary>Applies the decision only if the submitted revision is still awaiting review.</summary>
    [HttpPut("itinerary/{itineraryId:guid}/{id:guid}")]
    [Authorize(Roles = SecurityManager.EditorRole)]
    public async Task<IActionResult> Review(Guid itineraryId, Guid id, ReviewEconomicStop input, CancellationToken ct)
    {
        var decision = ProposalInputValidation.ReadReview(ModelState, input);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await packages.ReviewAsync(security.AuthorizeEditor(), itineraryId, id, decision.Revision,
            decision.Approve, decision.Reason, ct);
        return result == PackageOutcome.Saved ? NoContent() : ConflictOrMissing(result);
    }

    private async Task<IActionResult> Save(Guid? id, PackageRequest request, CancellationToken ct)
    {
        var input = PackageInputValidation.Read(ModelState, request);
        if (input is null) return ValidationProblem(ModelState);
        var result = await packages.SaveAsync(security.AuthorizeOperator(), id, input, ct);
        switch (result.Outcome)
        {
            case PackageOutcome.Saved:
                return id.HasValue
                    ? NoContent()
                    : StatusCode(StatusCodes.Status201Created, new { id = result.Id, status = "pending" });
            case PackageOutcome.InvalidExperiences:
                ModelState.AddModelError("experienceIds",
                    "Scegli solo tue esperienze approvate sullo stesso segmento dell’itinerario.");
                return ValidationProblem(ModelState);
            case PackageOutcome.InvalidPrice:
                return InvalidPrice(result.MaximumPrice!.Value);
            default:
                return ConflictOrMissing(result.Outcome);
        }
    }

    /// <summary>Includes the current price ceiling so the form can correct a stale estimate.</summary>
    private IActionResult InvalidPrice(decimal maximum)
    {
        var limit = maximum.ToString("N2", CultureInfo.GetCultureInfo("it-IT"));
        ModelState.AddModelError("price", maximum == 0
            ? "Prezzo massimo 0,00 €. Scegli esperienze con un totale di almeno 0,02 €."
            : $"Il prezzo per persona deve essere compreso tra 0,01 € e {limit} €, con al massimo due decimali.");
        var problem = new ValidationProblemDetails(ModelState) { Status = StatusCodes.Status400BadRequest };
        problem.Extensions["maximumPrice"] = maximum;
        return BadRequest(problem);
    }

    private IActionResult ConflictOrMissing(PackageOutcome outcome) => outcome switch
    {
        PackageOutcome.Closed => Problem(statusCode: StatusCodes.Status409Conflict,
            detail: "La partecipazione a questo itinerario è chiusa."),
        PackageOutcome.AlreadyPending => Problem(statusCode: StatusCodes.Status409Conflict,
            detail: "C’è già una modifica in attesa di approvazione per questo pacchetto. Attendi la decisione dell’editor."),
        PackageOutcome.Changed => Problem(statusCode: StatusCodes.Status409Conflict,
            detail: "Il pacchetto è cambiato o non è più disponibile. Aggiorna l’elenco."),
        _ => NotFound()
    };
}
