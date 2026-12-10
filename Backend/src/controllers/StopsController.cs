using GYI.Application;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace GYI.Controllers;

/// <summary>
/// Exposes fixed catalog stops and lets editors create them.
/// </summary>
[ApiController]
[Authorize(Roles = SecurityManager.EditorRole)]
[Route("api/stops")]
public sealed class StopsController(Coordinator coordinator) : ControllerBase
{
    /// <summary>
    /// Creates a fixed catalog stop proposed by the acting editor.
    /// </summary>
    /// <param name="input">The stop details.</param>
    /// <returns>201 with the new stop, 409 when a duplicate exists, or 400 when the input is invalid.</returns>
    [HttpPost]
    public async Task<ActionResult<Stop>> Create(DraftStopDetails input, CancellationToken ct)
    {
        StopInputValidation.Validate(ModelState, input);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var stop = await coordinator.CreateCatalogStopAsync(input, ct);
        return stop is null
            ? Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Una tappa del catalogo ha già lo stesso nome, le stesse coordinate o lo stesso URL della fonte.")
            : StatusCode(StatusCodes.Status201Created, stop);
    }

    /// <summary>
    /// Returns every catalog stop that is not owned by a draft itinerary.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Stop>>> Get(CancellationToken ct) =>
        Ok(await coordinator.GetStopsAsync(ct));

    /// <summary>
    /// Returns the fixed, accepted catalog stops that can be added to an itinerary.
    /// </summary>
    [HttpGet("fixed")]
    public async Task<ActionResult<IReadOnlyList<Stop>>> Fixed(CancellationToken ct) =>
        Ok(await coordinator.GetFixedStopsAsync(ct));

    /// <summary>Approves a pending operator proposal.</summary>
    [HttpPut("{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, CancellationToken ct) =>
        await coordinator.ApproveOperatorProposalAsync(id, ct) ? NoContent() : NotFound();
}
