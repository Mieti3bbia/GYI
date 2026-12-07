using FYI.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace FYI.Controllers;

/// <summary>
/// Manages demo cookie sessions.
/// </summary>
[ApiController]
[Route("api/session")]
public sealed class SessionController(SecurityManager security) : ControllerBase
{
    /// <summary>
    /// Signs a demo user in and starts a session cookie.
    /// </summary>
    /// <param name="input">The submitted credentials.</param>
    /// <returns>The user's identifier and role, or 401 when the credentials are invalid.</returns>
    [HttpPost]
    public async Task<IActionResult> Login(DemoCredentials input)
    {
        var actor = security.Authenticate(input.Username, input.Password);
        if (actor is null)
        {
            return Unauthorized();
        }
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, actor);
        return Ok(Describe(actor));
    }

    /// <summary>
    /// Returns the signed-in user's identifier and role.
    /// </summary>
    /// <returns>The session identity, or 401 when no user is signed in.</returns>
    [HttpGet]
    [Authorize]
    [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Current() => Ok(Describe(User));

    private static object Describe(ClaimsPrincipal actor) => new
    {
        id = actor.FindFirstValue(ClaimTypes.NameIdentifier),
        role = actor.FindFirstValue(ClaimTypes.Role)
    };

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
public sealed record DemoCredentials(string? Username, string? Password);
