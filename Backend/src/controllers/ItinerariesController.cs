using GYI.Application;
using GYI.Managers.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GYI.Controllers;

[ApiController]
[Authorize(Roles = SecurityManager.EditorRole)]
[Route("api/itineraries")]
public sealed class ItinerariesController(SecurityManager security, DraftStore drafts) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<DraftSummary>> Create(DraftInput input, CancellationToken ct)
    {
        ValidateText("title", input.Title);
        ValidateText("theme", input.Theme);
        ValidateText("description", input.Description);
        ValidateText("geographicArea", input.GeographicArea);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var draft = await drafts.CreateAsync(security.AuthorizeEditor(), input, ct);
        if (draft is null)
        {
            ModelState.AddModelError("title", "Esiste già un itinerario con questo titolo.");
            return ValidationProblem(statusCode: StatusCodes.Status409Conflict, modelStateDictionary: ModelState);
        }
        return CreatedAtAction(nameof(Detail), new { id = draft.Id }, draft);
    }

    [HttpGet("mine")]
    public async Task<ActionResult<IReadOnlyList<DraftSummary>>> Mine(CancellationToken ct) =>
        Ok(await drafts.ListAsync(security.AuthorizeEditor(), ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<DraftDetail>> Detail(Guid id, CancellationToken ct)
    {
        var draft = await drafts.GetAsync(security.AuthorizeEditor(), id, ct);
        return draft is null ? NotFound() : Ok(draft);
    }

    private void ValidateText(string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) ModelState.AddModelError(field, "Campo obbligatorio.");
        else if (value.Contains('\0')) ModelState.AddModelError(field, "Il campo contiene un carattere non valido.");
    }
}
