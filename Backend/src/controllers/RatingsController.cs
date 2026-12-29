using FYI.Application;
using FYI.Managers.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;

namespace FYI.Controllers;

/// <summary>Anonymous votes and the responsible editor's separate comment moderation view.</summary>
[ApiController]
[Route("api/economic-stops")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RatingsController(IRatingStore ratings, SecurityManager security,
    IDataProtectionProvider protection) : ControllerBase
{
    private const string PublicPath = "{experienceId:guid}/ratings";
    private const string EditorPath = "itinerary/{itineraryId:guid}/" + PublicPath;
    private readonly RatingSession sessions = new(protection);

    [AllowAnonymous]
    [HttpGet(PublicPath)]
    public async Task<IActionResult> Public(Guid experienceId, CancellationToken ct)
    {
        var current = sessions.Read(Request);
        var session = current ?? Guid.NewGuid();
        var result = await ratings.PublicAsync(experienceId, session, ct);
        if (result is null) return Unavailable();
        if (!current.HasValue) sessions.Issue(HttpContext, session);
        return Ok(result);
    }

    [AllowAnonymous]
    [HttpPut(PublicPath + "/mine")]
    public async Task<IActionResult> Save(Guid experienceId, RateExperience input, CancellationToken ct)
    {
        // Count Unicode characters like PostgreSQL, including supplementary characters such as emoji.
        if (input.Comment is { } text && (text.Contains('\0') || text.EnumerateRunes().Count() > 500))
            ModelState.AddModelError("comment", "Inserisci un commento valido di massimo 500 caratteri.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var current = sessions.Read(Request);
        var session = current ?? Guid.NewGuid();
        var comment = string.IsNullOrWhiteSpace(input.Comment) ? null : input.Comment.Trim();
        if (!await ratings.SaveAsync(experienceId, session, input.Score!.Value, comment, ct))
            return Unavailable();
        if (!current.HasValue) sessions.Issue(HttpContext, session);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpDelete(PublicPath + "/mine")]
    public async Task<IActionResult> Delete(Guid experienceId, CancellationToken ct) =>
        sessions.Read(Request) is { } session && await ratings.DeleteAsync(experienceId, session, ct)
            ? NoContent() : NotFound();

    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpGet(EditorPath)]
    public async Task<IActionResult> ForEditor(Guid itineraryId, Guid experienceId, CancellationToken ct)
    {
        var result = await ratings.ForEditorAsync(security.AuthorizeEditor(), itineraryId, experienceId, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpPut(EditorPath + "/{commentId:guid}/hide")]
    public async Task<IActionResult> Hide(Guid itineraryId, Guid experienceId, Guid commentId,
        HideComment input, CancellationToken ct)
    {
        if (input.Reason?.Contains('\0') == true)
            ModelState.AddModelError("reason", "Indica una motivazione valida.");
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        return await ratings.HideAsync(security.AuthorizeEditor(), itineraryId, experienceId, commentId,
            input.Reason!.Trim(), ct) ? NoContent() : NotFound();
    }

    private ObjectResult Unavailable() => Problem(statusCode: StatusCodes.Status404NotFound,
        detail: "Puoi valutare solo esperienze approvate di itinerari pubblicati.");
}
