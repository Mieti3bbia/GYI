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
    [HttpPost("public/{id:guid}/shares")]
    public async Task<ActionResult<RouteReference>> Create(Guid id, CreateSharedRoute input, CancellationToken ct)
    {
        if (!Valid(input)) return ValidationProblem(ModelState);
        var link = await store.CreateAsync(id, input.ExperienceIds ?? [], input.PackageIds ?? [], input.PackageRevisions, ct);
        if (link is null) return InvalidSelection();
        return CreatedAtAction(nameof(Open), new { reference = link.Reference }, link);
    }

    [HttpPost("public/{id:guid}/summary")]
    public async Task<ActionResult<VisitSelection>> Preview(Guid id, CreateSharedRoute input, CancellationToken ct)
    {
        if (!Valid(input)) return ValidationProblem(ModelState);
        var selection = await store.PreviewAsync(id, input.ExperienceIds ?? [], input.PackageIds ?? [], input.PackageRevisions, ct);
        return selection is null ? InvalidSelection() : Ok(selection);
    }

    private bool Valid(CreateSharedRoute input)
    {
        static bool Invalid(Guid[] ids) => ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Length;
        if ((input.ExperienceIds is null && input.PackageIds is null) || Invalid(input.ExperienceIds ?? []))
            ModelState.AddModelError("experienceIds", "Seleziona esperienze valide e distinte.");
        if (Invalid(input.PackageIds ?? []))
            ModelState.AddModelError("packageIds", "Seleziona pacchetti validi e distinti.");
        if (input.PackageRevisions is { } versions &&
            (versions.Length != (input.PackageIds?.Length ?? 0) || versions.Any(revision => revision < 1)))
            ModelState.AddModelError("packageRevisions", "Indica una versione valida per ciascun pacchetto selezionato.");
        return ModelState.IsValid;
    }

    private ObjectResult InvalidSelection() => Problem(statusCode: StatusCodes.Status409Conflict,
        detail: "Verifica che il percorso e le offerte siano disponibili. Non puoi scegliere la stessa esperienza più volte, anche in un pacchetto.");

    [HttpGet("shared/{reference?}")]
    public async Task<ActionResult<SharedRouteSummary>> Open(string? reference, CancellationToken ct)
    {
        if (!Guid.TryParseExact(reference, "D", out var key)) return InvalidLink();

        var (status, route) = await store.ResolveAsync(key, ct);
        return status switch
        {
            SharedRouteStatus.Available when route is not null => Ok(new SharedRouteSummary(
                ItineraryDetail.ForVisitor(route.Itinerary, route.Variants),
                route.Selection.Experiences.Select(item => item.Id).ToArray(),
                route.Selection.UnavailableExperiences, route.ExpiresAt,
                route.Selection.Packages.Select(item => item.Id).ToArray(),
                route.Selection.UnavailablePackages, route.Selection.TotalPrice, route.Selection.ModifiedPackages)),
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
