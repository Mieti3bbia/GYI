using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using FYI.Application;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FYI.Controllers;

// Keep malformed prices until the store can report the actual limit for the selected experiences.
public sealed record PackageRequest(string? Name, Guid[]? ExperienceIds, JsonElement Price,
    [Range(1, int.MaxValue)] int? Revision = null);

[ApiController]
[Route("api/packages")]
public sealed class PackagesController(SecurityManager security, IPackageStore packages) : ControllerBase
{
    [HttpGet("mine")]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public async Task<IActionResult> Mine(CancellationToken ct) =>
        Ok(await packages.MineAsync(security.AuthorizeOperator(), ct));

    [HttpPost]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public Task<IActionResult> Create(PackageRequest input, CancellationToken ct) => Save(null, input, ct);

    [HttpPut("mine/{id:guid}")]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public Task<IActionResult> Update(Guid id, PackageRequest input, CancellationToken ct) => Save(id, input, ct);

    [HttpDelete("mine/{id:guid}")]
    [Authorize(Roles = SecurityManager.OperatorRole)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        await packages.DeleteAsync(security.AuthorizeOperator(), id, ct) ? NoContent() : NotFound();

    [HttpPut("itinerary/{itineraryId:guid}/{id:guid}")]
    [Authorize(Roles = SecurityManager.EditorRole)]
    public async Task<IActionResult> Review(Guid itineraryId, Guid id, ReviewEconomicStop input, CancellationToken ct)
    {
        if (input.Approve != true) StopInputValidation.ValidateText(ModelState, "reason", input.Reason);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var result = await packages.ReviewAsync(security.AuthorizeEditor(), itineraryId, id, input.Revision ?? 1,
            input.Approve == true, input.Approve == true ? null : input.Reason!.Trim(), ct);
        return result == PackageOutcome.Saved ? NoContent() : ConflictOrMissing(result);
    }

    private async Task<IActionResult> Save(Guid? id, PackageRequest request, CancellationToken ct)
    {
        StopInputValidation.ValidateText(ModelState, "name", request.Name);
        var ids = request.ExperienceIds ?? [];
        if (ids.Length < 2 || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Length)
            ModelState.AddModelError("experienceIds", "Seleziona almeno due esperienze distinte.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        decimal? price = request.Price.ValueKind == JsonValueKind.Number && request.Price.TryGetDecimal(out var amount)
            ? amount : null;
        var result = await packages.SaveAsync(security.AuthorizeOperator(), id,
            new(request.Name!.Trim(), price, ids, request.Revision), ct);
        switch (result.Outcome)
        {
            case PackageOutcome.Saved:
                return id.HasValue ? NoContent() : StatusCode(201, new { id = result.Id, status = "pending" });
            case PackageOutcome.InvalidExperiences:
                ModelState.AddModelError("experienceIds",
                    "Scegli solo tue esperienze approvate sullo stesso segmento dell’itinerario.");
                return ValidationProblem(ModelState);
            case PackageOutcome.InvalidPrice:
                var maximum = result.MaximumPrice!.Value;
                var limit = maximum.ToString("N2", CultureInfo.GetCultureInfo("it-IT"));
                ModelState.AddModelError("price", maximum == 0
                    ? "Prezzo massimo 0,00 €. Scegli esperienze con un totale di almeno 0,02 €."
                    : $"Il prezzo per persona deve essere compreso tra 0,01 € e {limit} €, con al massimo due decimali.");
                var problem = new ValidationProblemDetails(ModelState) { Status = 400 };
                problem.Extensions["maximumPrice"] = maximum;
                return BadRequest(problem);
            default:
                return ConflictOrMissing(result.Outcome);
        }
    }

    private IActionResult ConflictOrMissing(PackageOutcome outcome) => outcome switch
    {
        PackageOutcome.Closed => Problem(statusCode: 409, detail: "La partecipazione a questo itinerario è chiusa."),
        PackageOutcome.Changed => Problem(statusCode: 409,
            detail: "Il pacchetto è cambiato o non è più disponibile. Aggiorna l’elenco."),
        _ => NotFound()
    };
}
