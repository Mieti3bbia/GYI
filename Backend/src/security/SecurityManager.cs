using System.Security.Claims;
using FYI.Demo;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace FYI.Application;

/// <summary>
/// Authenticates demo users and resolves their identities from the request.
/// </summary>
/// <remarks>
/// Authentication succeeds only in the Development environment; it exists to support local use.
/// </remarks>
public sealed class SecurityManager(
    IWebHostEnvironment environment, IConfiguration configuration, IHttpContextAccessor httpContext)
{
    /// <summary>The role required to access editor-only routes.</summary>
    public const string EditorRole = "Editor";
    /// <summary>The role required to access operator proposals and notifications.</summary>
    public const string OperatorRole = "EconomicOperator";

    /// <summary>
    /// Authenticates a development account from its credentials.
    /// </summary>
    public ClaimsPrincipal? Authenticate(string? username, string? password)
    {
        if (!environment.IsDevelopment()) return null;

        var (id, passwordKey, role) = username switch
        {
            "editor" => (DemoEditor.Id, "Demo:EditorPassword", EditorRole),
            "editor2" => (DemoEditor.SecondId, "Demo:Editor2Password", EditorRole),
            "economicoperator" => (DemoEditor.OperatorId, "Demo:OperatorPassword", OperatorRole),
            "economicoperator2" => (DemoEditor.SecondOperatorId, "Demo:Operator2Password", OperatorRole),
            _ => (Guid.Empty, string.Empty, string.Empty)
        };
        if (id == Guid.Empty || password != (configuration[passwordKey] ?? username))
        {
            return null;
        }

        return new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, id.ToString()),
            new Claim(ClaimTypes.Role, role)
        ], CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>
    /// Returns the acting editor's identifier from the current request.
    /// </summary>
    /// <returns>The authenticated editor's identifier.</returns>
    /// <exception cref="UnauthorizedAccessException">The current request is not an authenticated editor.</exception>
    public Guid AuthorizeEditor() => Authorize(EditorRole);

    /// <summary>Returns the current operator's user ID after checking the role and identifier claim.</summary>
    public Guid AuthorizeOperator() => Authorize(OperatorRole);

    private Guid Authorize(string role)
    {
        var actor = httpContext.HttpContext?.User;
        if (actor?.IsInRole(role) == true &&
            Guid.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            return id;
        }
        throw new UnauthorizedAccessException();
    }
}
