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

    /// <summary>Returns the public scores and the visitor's vote, issuing a session only for an available experience.</summary>
    [AllowAnonymous]
    [HttpGet(PublicPath)]
    public async Task<IActionResult> Public(Guid experienceId, CancellationToken ct)
    {
        var session = new RatingSession(HttpContext, protection);
        var result = await ratings.PublicAsync(experienceId, session.Id, ct);
        if (result is null) return Unavailable();
        session.IssueIfNew();
        return Ok(result);
    }

    /// <summary>Creates or updates the current session's vote after checking the optional comment.</summary>
    [AllowAnonymous]
    [HttpPut(PublicPath + "/mine")]
    public async Task<IActionResult> Save(Guid experienceId, RateExperience input, CancellationToken ct)
    {
        var comment = RatingInputValidation.ReadComment(ModelState, input.Comment);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var session = new RatingSession(HttpContext, protection);
        if (!await ratings.SaveAsync(experienceId, session.Id, input.Score!.Value, comment, ct))
            return Unavailable();
        session.IssueIfNew();
        return NoContent();
    }

    /// <summary>Deletes an existing vote without creating a session for a first-time visitor.</summary>
    [AllowAnonymous]
    [HttpDelete(PublicPath + "/mine")]
    public async Task<IActionResult> Delete(Guid experienceId, CancellationToken ct)
    {
        var session = new RatingSession(HttpContext, protection);
        if (session.ExistingId is not { } id) return NotFound();
        return await ratings.DeleteAsync(experienceId, id, ct) ? NoContent() : NotFound();
    }

    /// <summary>Shows moderation details only to the editor who owns the itinerary.</summary>
    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpGet(EditorPath)]
    public async Task<IActionResult> ForEditor(Guid itineraryId, Guid experienceId, CancellationToken ct)
    {
        var result = await ratings.ForEditorAsync(security.AuthorizeEditor(), itineraryId, experienceId, ct);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>Hides the specified comment version and records the editor's reason.</summary>
    [Authorize(Roles = SecurityManager.EditorRole)]
    [HttpPut(EditorPath + "/{commentId:guid}/hide")]
    public async Task<IActionResult> Hide(Guid itineraryId, Guid experienceId, Guid commentId,
        HideComment input, CancellationToken ct)
    {
        var reason = RatingInputValidation.ReadReason(ModelState, input.Reason!);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        return await ratings.HideAsync(security.AuthorizeEditor(), itineraryId, experienceId, commentId,
            reason, ct) ? NoContent() : NotFound();
    }

    private ObjectResult Unavailable() => Problem(statusCode: StatusCodes.Status404NotFound,
        detail: "Puoi valutare solo esperienze approvate di itinerari pubblicati.");
}
