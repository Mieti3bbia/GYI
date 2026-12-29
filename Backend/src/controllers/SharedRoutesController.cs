using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FYI.Controllers;

/// <summary>Creates and opens expiring public links to customised itineraries.</summary>
[ApiController]
[AllowAnonymous]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[Route("api/itineraries")]
public sealed class SharedRoutesController(ISharedRouteStore store) : ControllerBase
{
    /// <summary>Issues an expiring reference after validating the complete selection against the public route.</summary>
    [HttpPost("public/{id:guid}/shares")]
    public async Task<ActionResult<RouteReference>> Create(Guid id, CreateSharedRoute input, CancellationToken ct)
    {
        if (!SharedRouteInputValidation.IsValid(ModelState, input)) return ValidationProblem(ModelState);
        var link = await store.CreateAsync(id, input.ExperienceIds ?? [], input.PackageIds ?? [],
            input.PackageRevisions, ct);
        if (link is null) return InvalidSelection();
        return CreatedAtAction(nameof(Open), new { reference = link.Reference }, link);
    }

    /// <summary>Computes current costs and checks visit dates without persisting the visitor's schedule.</summary>
    [HttpPost("public/{id:guid}/summary")]
    public async Task<ActionResult<VisitSelection>> Preview(Guid id, CreateSharedRoute input, CancellationToken ct)
    {
        if (!SharedRouteInputValidation.IsValid(ModelState, input)) return ValidationProblem(ModelState);
        var selection = await store.PreviewAsync(id, input.ExperienceIds ?? [], input.PackageIds ?? [],
            input.PackageRevisions, ct);
        if (selection is null) return InvalidSelection();

        // Validate and evaluate every date against the same instant, including the exact deadline.
        var now = DateTimeOffset.UtcNow;
        var dates = VisitScheduleValidation.Read(ModelState, selection.SelectedExperiences, input.PlannedVisits, now);
        return dates is null ? ValidationProblem(ModelState) : Ok(selection.WithSchedule(dates, now));
    }

    private ObjectResult InvalidSelection() => Problem(statusCode: StatusCodes.Status409Conflict,
        detail: "Verifica che il percorso e le offerte siano disponibili. Non puoi scegliere la stessa esperienza più volte, anche in un pacchetto.");

    /// <summary>Rebuilds a shared route at current prices or reports why the reference is unavailable.</summary>
    [HttpGet("shared/{reference?}")]
    public async Task<ActionResult<SharedRouteSummary>> Open(string? reference, CancellationToken ct)
    {
        if (!Guid.TryParseExact(reference, "D", out var key)) return InvalidLink();

        var (status, route) = await store.ResolveAsync(key, ct);
        return status switch
        {
            SharedRouteStatus.Available when route is not null => Ok(SharedRouteSummary.From(route)),
            SharedRouteStatus.Withdrawn => Problem(statusCode: StatusCodes.Status410Gone,
                detail: "L’itinerario è stato ritirato dalla pubblicazione. Il riepilogo non è più disponibile."),
            SharedRouteStatus.Unpublished => Problem(statusCode: StatusCodes.Status410Gone,
                detail: "L’itinerario al momento non è pubblicato. Il riepilogo non è disponibile."),
            _ => InvalidLink()
        };
    }

    private ObjectResult InvalidLink() => Problem(statusCode: StatusCodes.Status404NotFound,
        detail: "Il link del riepilogo non è valido o è scaduto.");
}
