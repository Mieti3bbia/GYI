using FYI.Application;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace FYI.Controllers;

/// <summary>
/// Exposes fixed catalog stops and lets editors create them.
/// </summary>
[ApiController]
[Authorize(Roles = SecurityManager.EditorRole)]
[Route("api/stops")]
public sealed class StopsController(PostgresDBService database, SecurityManager security) : ControllerBase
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

        var stop = await database.CreateCatalogStopAsync(security.AuthorizeEditor(), input, ct);
        return stop is null
            ? Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Una tappa del catalogo ha già lo stesso nome, le stesse coordinate o lo stesso URL della fonte.")
            : StatusCode(StatusCodes.Status201Created, stop);
    }

    /// <summary>
    /// Returns every catalog stop that is not owned by a draft itinerary.
    /// </summary>
    [HttpGet]
    public Task<ActionResult<IReadOnlyList<Stop>>> Get(CancellationToken ct) => ListStops(fixedOnly: false, ct);

    /// <summary>
    /// Returns the fixed, accepted catalog stops that can be added to an itinerary.
    /// </summary>
    [HttpGet("fixed")]
    public Task<ActionResult<IReadOnlyList<Stop>>> Fixed(CancellationToken ct) => ListStops(fixedOnly: true, ct);

    private async Task<ActionResult<IReadOnlyList<Stop>>> ListStops(bool fixedOnly, CancellationToken ct)
    {
        security.AuthorizeEditor();
        return Ok(await database.GetStopsAsync(fixedOnly, ct));
    }
}
