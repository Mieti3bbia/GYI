using GYI.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;

namespace GYI.Controllers;

/// <summary>Authenticates registered accounts and the development demo editor.</summary>
[ApiController]
[Route("api/session")]
public sealed class SessionController(
    SecurityManager security,
    AuthenticationManager accounts,
    JwtTokenIssuer tokens,
    IWebHostEnvironment environment) : ControllerBase
{
    /// <summary>Authenticates an account and issues a signed JWT in an HTTP-only cookie.</summary>
    [HttpPost]
    public async Task<ActionResult<SessionIdentity>> Login(EditorCredentials input, CancellationToken ct)
    {
        AuthenticatedIdentity? identity;
        if (input.Email == "editor")
        {
            var actor = security.AuthenticateEditor(input.Email, input.Password);
            if (actor is null) return Unauthorized();
            identity = new AuthenticatedIdentity(
                Guid.Parse(actor.FindFirstValue(ClaimTypes.NameIdentifier)!),
                "editor",
                SecurityManager.EditorRole);
        }
        else
        {
            identity = await accounts.AuthenticateAsync(input.Email, input.Password, ct);
            if (identity is null) return Unauthorized();
        }

        return Ok(StartSession(identity));
    }

    /// <summary>Registers a new account with the Operator role and signs it in.</summary>
    [HttpPost("register")]
    public async Task<ActionResult<SessionIdentity>> Register(OperatorRegistration input, CancellationToken ct)
    {
        var identity = await accounts.RegisterOperatorAsync(
            input.FirstName!, input.LastName!, input.Email!, input.Password!, ct);
        if (identity is null)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict,
                detail: "Esiste già un account con questo indirizzo email.");
        }
        return StatusCode(StatusCodes.Status201Created, StartSession(identity));
    }

    /// <summary>Returns the signed-in account's identity and role.</summary>
    [HttpGet]
    [Authorize]
    public ActionResult<SessionIdentity> Current()
    {
        var id = User.FindFirstValue("sub");
        var email = User.FindFirstValue("email");
        var role = User.FindFirstValue("role");
        if (!Guid.TryParse(id, out var userId) || string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(role))
        {
            return Unauthorized();
        }
        return Ok(new SessionIdentity(userId, email, role));
    }

    /// <summary>Clears the browser's JWT cookie.</summary>
    [HttpDelete]
    public IActionResult Logout()
    {
        Response.Cookies.Delete(JwtTokenIssuer.CookieName, new CookieOptions
        {
            Path = "/",
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = !environment.IsDevelopment()
        });
        return NoContent();
    }

    private SessionIdentity StartSession(AuthenticatedIdentity identity)
    {
        Response.Cookies.Append(
            JwtTokenIssuer.CookieName,
            tokens.Create(identity.Id, identity.Email, identity.Role),
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Secure = !environment.IsDevelopment(),
                Path = "/",
                MaxAge = JwtTokenIssuer.Lifetime
            });
        return new SessionIdentity(identity.Id, identity.Email, identity.Role);
    }
}

/// <summary>Credentials submitted when signing in.</summary>
public sealed record EditorCredentials(string? Email, string? Password);

/// <summary>Registration details for an operator account.</summary>
public sealed record OperatorRegistration(
    [Required(ErrorMessage = "Inserisci il nome.")]
    [StringLength(100, ErrorMessage = "Il nome non può superare 100 caratteri.")]
    string? FirstName,
    [Required(ErrorMessage = "Inserisci il cognome.")]
    [StringLength(100, ErrorMessage = "Il cognome non può superare 100 caratteri.")]
    string? LastName,
    [Required(ErrorMessage = "Inserisci l'indirizzo email.")]
    [EmailAddress(ErrorMessage = "Inserisci un indirizzo email valido.")]
    [StringLength(254, ErrorMessage = "L'indirizzo email non può superare 254 caratteri.")]
    string? Email,
    [Required(ErrorMessage = "Inserisci una password.")]
    [StringLength(128, MinimumLength = 12, ErrorMessage = "La password deve contenere tra 12 e 128 caratteri.")]
    string? Password);

/// <summary>The authenticated identity returned by session endpoints.</summary>
public sealed record SessionIdentity(Guid Id, string Email, string Role);
