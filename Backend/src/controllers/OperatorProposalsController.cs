using GYI.Application;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GYI.Controllers;

/// <summary>Manages experience proposals owned by the authenticated operator.</summary>
[ApiController]
[Authorize(Roles = SecurityManager.OperatorRole)]
[Route("api/operator/proposals")]
public sealed class OperatorProposalsController(Coordinator coordinator) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<Stop>>> Mine(CancellationToken ct) =>
        Ok(await coordinator.GetOperatorProposalsAsync(ct));

    [HttpPost]
    public async Task<ActionResult<Stop>> Create(DraftStopDetails input, CancellationToken ct)
    {
        StopInputValidation.Validate(ModelState, input);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        var proposal = await coordinator.CreateOperatorProposalAsync(input, ct);
        return proposal is null
            ? Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Esiste già un'esperienza con lo stesso nome, le stesse coordinate o lo stesso URL della fonte.")
            : StatusCode(StatusCodes.Status201Created, proposal);
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, DraftStopDetails input, CancellationToken ct)
    {
        StopInputValidation.Validate(ModelState, input);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        return await coordinator.UpdateOperatorProposalAsync(id, input, ct) ? NoContent() : NotFound();
    }

    [HttpPut("{id:guid}/withdraw")]
    public async Task<IActionResult> Withdraw(Guid id, CancellationToken ct) =>
        await coordinator.WithdrawOperatorProposalAsync(id, ct) ? NoContent() : NotFound();

    [HttpGet("{id:guid}/history")]
    public async Task<ActionResult<IReadOnlyList<ProposalHistoryEntry>>> History(Guid id, CancellationToken ct)
    {
        var history = await coordinator.GetOperatorProposalHistoryAsync(id, ct);
        return history is null ? NotFound() : Ok(history);
    }
}
