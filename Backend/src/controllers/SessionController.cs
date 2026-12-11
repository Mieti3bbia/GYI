using GYI.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GYI.Controllers;

/// <summary>
/// Manages the demo editor's cookie session.
/// </summary>
[ApiController]
[Route("api/session")]
public sealed class SessionController(SecurityManager security) : ControllerBase
{
    /// <summary>
    /// Signs the demo editor in and starts a session cookie.
    /// </summary>
    /// <param name="input">The submitted credentials.</param>
    /// <returns>The editor's identifier, or 401 when the credentials are invalid.</returns>
    [HttpPost]
    public async Task<IActionResult> Login(EditorCredentials input)
    {
        var actor = security.AuthenticateEditor(input.Username, input.Password);
        if (actor is null)
        {
            return Unauthorized();
        }
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, actor);
        HttpContext.User = actor;
        return Ok(new { id = security.AuthorizeEditor() });
    }

    /// <summary>
    /// Returns the signed-in editor's identifier.
    /// </summary>
    /// <returns>The editor's identifier, or 401 when no editor is signed in.</returns>
    [HttpGet]
    [Authorize(Roles = SecurityManager.EditorRole)]
    public IActionResult Current() => Ok(new { id = security.AuthorizeEditor() });

    /// <summary>
    /// Ends the current session.
    /// </summary>
    [HttpDelete]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }
}

/// <summary>
/// The credentials submitted when signing in.
/// </summary>
/// <param name="Username">The editor username.</param>
/// <param name="Password">The editor password.</param>
public sealed record EditorCredentials(string? Username, string? Password);
