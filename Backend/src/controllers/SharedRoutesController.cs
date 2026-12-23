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
        var ids = input.ExperienceIds;
        if (ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Length)
        {
            ModelState.AddModelError("experienceIds", "Seleziona esperienze valide e distinte.");
            return ValidationProblem(ModelState);
        }

        var link = await store.CreateAsync(id, ids, ct);
        if (link is null)
            return Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Il percorso o le esperienze sono cambiati. Aggiorna l’itinerario e riprova.");
        return CreatedAtAction(nameof(Open), new { reference = link.Reference }, link);
    }

    [HttpGet("shared/{reference?}")]
    public async Task<ActionResult<SharedRouteSummary>> Open(string? reference, CancellationToken ct)
    {
        if (!Guid.TryParseExact(reference, "D", out var key)) return InvalidLink();

        var (status, route) = await store.ResolveAsync(key, ct);
        return status switch
        {
            SharedRouteStatus.Available when route is not null => Ok(new SharedRouteSummary(
                ItineraryDetail.ForVisitor(route.Itinerary, route.Variants), route.SelectedExperienceIds,
                route.UnavailableExperiences, route.ExpiresAt)),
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
