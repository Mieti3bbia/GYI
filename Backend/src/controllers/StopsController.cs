using GYI.Application;
using GYI.Managers.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GYI.Controllers;

[ApiController]
[Authorize(Roles = SecurityManager.EditorRole)]
[Route("api/itineraries/{itineraryId:guid}/stops")]
public sealed class StopsController(SecurityManager security, IStopStore stops) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<FixedStop>>> List(Guid itineraryId, CancellationToken ct)
    {
        var result = await stops.ListAsync(security.AuthorizeEditor(), itineraryId, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost]
    public async Task<ActionResult<FixedStop>> Create(Guid itineraryId, StopInput input, CancellationToken ct)
    {
        Validate(input);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var result = await stops.CreateAsync(security.AuthorizeEditor(), itineraryId, input, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{stopId:guid}")]
    public async Task<ActionResult<FixedStop>> Update(
        Guid itineraryId, Guid stopId, StopInput input, CancellationToken ct)
    {
        Validate(input);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        var result = await stops.UpdateAsync(security.AuthorizeEditor(), itineraryId, stopId, input, ct);
        return result is null ? NotFound() : Ok(result);
    }

    private void Validate(StopInput input)
    {
        ValidateText("name", input.Name);
        ValidateText("description", input.Description);
        if (input.Latitude is not (>= -90 and <= 90))
            ModelState.AddModelError("latitude", "La latitudine deve essere tra -90 e 90.");
        if (input.Longitude is not (>= -180 and <= 180))
            ModelState.AddModelError("longitude", "La longitudine deve essere tra -180 e 180.");
    }

    private void ValidateText(string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) ModelState.AddModelError(field, "Campo obbligatorio.");
        else if (value.Contains('\0')) ModelState.AddModelError(field, "Il campo contiene un carattere non valido.");
    }
}
