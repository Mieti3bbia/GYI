using System.Security.Claims;
using GYI.Application;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GYI.Controllers;

[ApiController]
[Route("api/session")]
public sealed class SessionController(SecurityManager security) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Login(LoginInput input, CancellationToken ct)
    {
        var user = await security.AuthenticateAsync(input.Email, input.Password, ct);
        if (user is null) return Unauthorized(new { message = "Email o password non validi." });
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Role, user.Role)
        ], CookieAuthenticationDefaults.AuthenticationScheme));
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return Ok(user);
    }

    [Authorize]
    [HttpGet]
    public IActionResult Current()
    {
        var id = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var email = User.FindFirstValue(ClaimTypes.Email);
        var role = User.FindFirstValue(ClaimTypes.Role);
        return Guid.TryParse(id, out var userId) && !string.IsNullOrEmpty(email) &&
               role is not null && SecurityManager.CanonicalRole(role) == role
            ? Ok(new SessionUser(userId, email, role))
            : Unauthorized();
    }

    [HttpDelete]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }
}

public sealed record LoginInput(string? Email, string? Password);
