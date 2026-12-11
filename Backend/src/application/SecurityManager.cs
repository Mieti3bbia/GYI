using System.Security.Claims;
using GYI.Managers.Database;
using Microsoft.AspNetCore.Identity;

namespace GYI.Application;

public sealed record SessionUser(Guid Id, string Email, string Role);

public sealed class SecurityManager(
    IHttpContextAccessor httpContext, IUserStore users, IPasswordHasher<UserAccount> hasher,
    ILogger<SecurityManager> logger)
{
    public const string EditorRole = "Editor";
    public const string OperatorRole = "EconomicOperator";
    public const string TouristRole = "Tourist";

    private static readonly UserAccount DummyUser = new(Guid.Empty, "", "", "");
    private readonly string dummyHash = hasher.HashPassword(DummyUser, Guid.NewGuid().ToString());

    public async Task<SessionUser?> AuthenticateAsync(string? email, string? password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email) || email.Length > 320 ||
            string.IsNullOrEmpty(password) || password.Length > 1024)
            return null;

        var user = await users.FindByEmailAsync(email.Trim(), ct);
        PasswordVerificationResult result;
        try
        {
            result = hasher.VerifyHashedPassword(user ?? DummyUser, user?.PasswordHash ?? dummyHash, password);
        }
        catch (FormatException)
        {
            logger.LogWarning("A user record contains an invalid password hash.");
            hasher.VerifyHashedPassword(DummyUser, dummyHash, password);
            return null;
        }
        if (user is null || result == PasswordVerificationResult.Failed) return null;
        var role = CanonicalRole(user.Role);
        if (role is null)
        {
            logger.LogError("A user record references an unsupported role.");
            return null;
        }
        return new SessionUser(user.Id, user.Email, role);
    }

    public static string? CanonicalRole(string role) => role.Trim().ToLowerInvariant() switch
    {
        "editor" => EditorRole,
        "economicoperator" => OperatorRole,
        "tourist" => TouristRole,
        _ => null
    };

    public Guid AuthorizeEditor()
    {
        var actor = httpContext.HttpContext?.User;
        if (actor?.IsInRole(EditorRole) == true &&
            Guid.TryParse(actor.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
            return id;
        throw new UnauthorizedAccessException();
    }
}
