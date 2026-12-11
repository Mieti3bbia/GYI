using System.Security.Claims;
using GYI.Demo;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace GYI.Application;

/// <summary>
/// Authenticates the demo editor and resolves the acting editor's identity from the request.
/// </summary>
/// <remarks>
/// Authentication succeeds only in the Development environment; it exists to support local use.
/// </remarks>
public sealed class SecurityManager(
    IWebHostEnvironment environment, IConfiguration configuration, IHttpContextAccessor httpContext)
{
    /// <summary>The role required to access editor-only routes.</summary>
    public const string EditorRole = "Editor";

    /// <summary>
    /// Authenticates the demo editor from a username and password.
    /// </summary>
    /// <param name="username">The submitted username, which must be <c>editor</c>.</param>
    /// <param name="password">The submitted password, which must match <c>Demo:EditorPassword</c>.</param>
    /// <returns>The editor's claims principal, or <see langword="null"/> when the credentials are
    /// wrong or the environment is not Development.</returns>
    public ClaimsPrincipal? AuthenticateEditor(string? username, string? password)
    {
        if (!environment.IsDevelopment() || username != "editor" ||
            password != (configuration["Demo:EditorPassword"] ?? "editor"))
        {
            return null;
        }

        return new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, DemoEditor.Id.ToString()),
            new Claim(ClaimTypes.Role, EditorRole)
        ], CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>
    /// Returns the acting editor's identifier from the current request.
    /// </summary>
    /// <returns>The authenticated editor's identifier.</returns>
    /// <exception cref="UnauthorizedAccessException">The current request is not an authenticated editor.</exception>
    public Guid AuthorizeEditor()
    {
        var actor = httpContext.HttpContext?.User;
        if (actor?.IsInRole(EditorRole) == true &&
            Guid.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            return id;
        }
        throw new UnauthorizedAccessException();
    }
}
