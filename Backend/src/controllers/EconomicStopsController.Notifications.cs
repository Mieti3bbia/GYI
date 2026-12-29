using System.Globalization;
using FYI.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FYI.Controllers;

/// <summary>Manages the operator's delivery preferences, geographic filters and notification inbox.</summary>
public sealed partial class EconomicStopsController
{
    /// <summary>Assigns the current operator's radius for future opening notices.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("activity-area")]
    public async Task<IActionResult> SaveArea(ActivityAreaInput input, CancellationToken ct)
    {
        await proposals.SetActivityAreaAsync(security.AuthorizeOperator(), input.ToArea(), ct);
        return NoContent();
    }

    /// <summary>Disables radius matching without affecting CAPs or stored messages.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpDelete("activity-area")]
    public async Task<IActionResult> ClearArea(CancellationToken ct)
    {
        await proposals.SetActivityAreaAsync(security.AuthorizeOperator(), null, ct);
        return NoContent();
    }

    /// <summary>Returns the operator's activity CAPs, delivery preference, and messages.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpGet("notifications")]
    public async Task<IActionResult> Inbox(CancellationToken ct) =>
        Ok(await proposals.GetInboxAsync(security.AuthorizeOperator(), ct));

    /// <summary>Adds a validated postal code on PUT and removes it on DELETE for the current operator.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("activity-caps/{cap}")]
    [HttpDelete("activity-caps/{cap}")]
    public async Task<IActionResult> ChangeActivityCap(string cap, CancellationToken ct)
    {
        StopInputValidation.ValidateCap(ModelState, cap);
        if (!ModelState.IsValid) return ValidationProblem(ModelState);

        await proposals.SetActivityCapAsync(security.AuthorizeOperator(), int.Parse(cap, CultureInfo.InvariantCulture),
            HttpMethods.IsPut(Request.Method), ct);
        return NoContent();
    }

    /// <summary>Marks a message in the current operator's inbox as read.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("notifications/{id:guid}/read")]
    public async Task<IActionResult> ReadNotification(Guid id, CancellationToken ct) =>
        await proposals.ReadNotificationAsync(security.AuthorizeOperator(), id, ct) ? NoContent() : NotFound();

    /// <summary>Updates the current operator's preference for new opportunity notices.</summary>
    [Authorize(Roles = SecurityManager.OperatorRole)]
    [HttpPut("notifications/settings")]
    public async Task<IActionResult> UpdateNotificationSettings(NotificationSettingsInput input, CancellationToken ct) =>
        await proposals.SetNotificationsEnabledAsync(security.AuthorizeOperator(), input.NotificationsEnabled!.Value, ct)
            ? NoContent() : NotFound();
}
