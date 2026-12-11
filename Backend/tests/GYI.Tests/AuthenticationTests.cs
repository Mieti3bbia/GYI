using System.Security.Claims;
using GYI.Application;
using GYI.Controllers;
using GYI.Managers.Database;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace GYI.Tests;

public sealed class AuthenticationTests
{
    private const string Password = "example-password-for-test";
    private readonly PasswordHasher<UserAccount> hasher = new();
    private readonly HttpContextAccessor context = new();

    [Theory]
    [InlineData("Editor", "Editor")]
    [InlineData(" economicoperator ", "EconomicOperator")]
    [InlineData("TOURIST", "Tourist")]
    public async Task LoginUsesStoredHashAndCanonicalRole(string storedRole, string expectedRole)
    {
        var user = NewUser(storedRole);
        var security = CreateSecurity(user);

        var result = await security.AuthenticateAsync(user.Email, Password, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(user.Id, result.Id);
        Assert.Equal(expectedRole, result.Role);
        Assert.NotEqual(Password, user.PasswordHash);
    }

    [Fact]
    public async Task WrongMissingOrInvalidCredentialsAreRejected()
    {
        var user = NewUser("Editor");
        var security = CreateSecurity(user);
        Assert.Null(await security.AuthenticateAsync(user.Email, "wrong", CancellationToken.None));
        Assert.Null(await security.AuthenticateAsync("unknown@example.invalid", Password, CancellationToken.None));
        Assert.Null(await security.AuthenticateAsync(null, Password, CancellationToken.None));
        Assert.Null(await CreateSecurity(user with { PasswordHash = "!" })
            .AuthenticateAsync(user.Email, Password, CancellationToken.None));
        Assert.Null(await CreateSecurity(user with { Role = "Unknown" })
            .AuthenticateAsync(user.Email, Password, CancellationToken.None));
    }

    [Fact]
    public async Task LoginReturnsUnauthorizedForInvalidCredentials()
    {
        var user = NewUser("Editor");
        var controller = new SessionController(CreateSecurity(user));

        var result = await controller.Login(new LoginInput(user.Email, "wrong"), CancellationToken.None);

        Assert.IsType<UnauthorizedObjectResult>(result);
    }

    [Fact]
    public void DraftAccessRequiresEditorRole()
    {
        var id = Guid.NewGuid();
        var security = CreateSecurity(null);
        context.HttpContext = new DefaultHttpContext
        {
            User = Principal(id, "Editor")
        };
        Assert.Equal(id, security.AuthorizeEditor());

        context.HttpContext.User = Principal(id, "EconomicOperator");
        Assert.Throws<UnauthorizedAccessException>(() => security.AuthorizeEditor());
        context.HttpContext.User = new ClaimsPrincipal();
        Assert.Throws<UnauthorizedAccessException>(() => security.AuthorizeEditor());
    }

    [Fact]
    public async Task DefaultUsersCanAuthenticateAndAreNotOverwrittenOnRetry()
    {
        var users = new MutableUsers();
        using var output = new StringWriter();
        using var error = new StringWriter();

        var result = await UserProvisioner.CreateDefaultUsersAsync(users, hasher, _ => Password, output, error);
        Assert.Equal(0, result);
        var security = new SecurityManager(context, users, hasher, NullLogger<SecurityManager>.Instance);
        foreach (var (email, role) in new[]
        {
            ("editor@gyi.local", "Editor"),
            ("operator@gyi.local", "EconomicOperator"),
            ("tourist@gyi.local", "Tourist")
        })
        {
            var user = await security.AuthenticateAsync(email, Password, CancellationToken.None);
            Assert.NotNull(user);
            Assert.Equal(role, user.Role);
        }

        result = await UserProvisioner.CreateDefaultUsersAsync(users, hasher,
            _ => throw new InvalidOperationException("Existing users must not require a password."), output, error);
        Assert.Equal(0, result);
        Assert.Equal(3, users.Count);
    }

    [Fact]
    public async Task DefaultUsersStopForInvalidPasswordAndCanResume()
    {
        var users = new MutableUsers();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var result = await UserProvisioner.CreateDefaultUsersAsync(users, hasher,
            email => email == "operator@gyi.local" ? "short" : Password, output, error);
        Assert.Equal(1, result);
        Assert.Equal(1, users.Count);
        Assert.Contains("Password non valida", error.ToString());

        result = await UserProvisioner.CreateDefaultUsersAsync(users, hasher, _ => Password, output, error);
        Assert.Equal(0, result);
        Assert.Equal(3, users.Count);
    }

    [Fact]
    public async Task DefaultUsersRejectExistingEmailWithDifferentRole()
    {
        var users = new MutableUsers();
        await users.CreateAsync("Existing", "User", "editor@gyi.local", "existing-hash", "Tourist",
            CancellationToken.None);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var result = await UserProvisioner.CreateDefaultUsersAsync(users, hasher,
            _ => throw new InvalidOperationException("Conflicting accounts must not be changed."), output, error);
        Assert.Equal(1, result);
        Assert.Equal(1, users.Count);
        Assert.Contains("ruolo diverso", error.ToString());
    }

    private UserAccount NewUser(string role)
    {
        var user = new UserAccount(Guid.NewGuid(), "editor@example.invalid", "", role);
        return user with { PasswordHash = hasher.HashPassword(user, Password) };
    }

    private SecurityManager CreateSecurity(UserAccount? user) =>
        new(context, new FakeUsers(user), hasher, NullLogger<SecurityManager>.Instance);

    private static ClaimsPrincipal Principal(Guid id, string role) =>
        new(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim(ClaimTypes.Role, role)
        ], "test"));

    private sealed class FakeUsers(UserAccount? user) : IUserStore
    {
        public Task<UserAccount?> FindByEmailAsync(string email, CancellationToken ct) =>
            Task.FromResult(user is not null && string.Equals(email, user.Email, StringComparison.OrdinalIgnoreCase)
                ? user : null);

        public Task<Guid?> CreateAsync(
            string firstName, string lastName, string email, string passwordHash, string role, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class MutableUsers : IUserStore
    {
        private readonly Dictionary<string, UserAccount> users = new(StringComparer.OrdinalIgnoreCase);
        public int Count => users.Count;

        public Task<UserAccount?> FindByEmailAsync(string email, CancellationToken ct) =>
            Task.FromResult(users.GetValueOrDefault(email));

        public Task<Guid?> CreateAsync(
            string firstName, string lastName, string email, string passwordHash, string role, CancellationToken ct)
        {
            var user = new UserAccount(Guid.NewGuid(), email, passwordHash, role);
            users.Add(email, user);
            return Task.FromResult<Guid?>(user.Id);
        }
    }
}
