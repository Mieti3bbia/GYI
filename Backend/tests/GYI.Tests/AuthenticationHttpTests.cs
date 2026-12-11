using System.Net;
using System.Net.Http.Json;
using GYI.Application;
using GYI.Controllers;
using GYI.Managers.Database;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace GYI.Tests;

public sealed class AuthenticationHttpTests
{
    private const string Password = "example-password-for-test";

    [Fact]
    public async Task LoginRestoresSessionAndLogoutRemovesBrowserCookie()
    {
        await using var app = await CreateServerAsync();
        using var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
        var wrong = await client.PostAsJsonAsync("/api/session",
            new { email = "editor@example.invalid", password = "wrong" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = "editor@example.invalid",
            ["password"] = Password
        });
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.PostAsync("/api/session", form)).StatusCode);

        var response = await client.PostAsJsonAsync("/api/session",
            new { email = "editor@example.invalid", password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<SessionUser>();
        Assert.NotNull(login);
        Assert.Equal("Editor", login.Role);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);

        var current = await client.GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal(login, await current.Content.ReadFromJsonAsync<SessionUser>());

        var logout = await client.DeleteAsync("/api/session");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Contains("expires=", Assert.Single(logout.Headers.GetValues("Set-Cookie")),
            StringComparison.OrdinalIgnoreCase);
        client.DefaultRequestHeaders.Remove("Cookie");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
    }

    [Fact]
    public async Task DraftEndpointRejectsAnonymousOtherRolesAndForgedCookies()
    {
        await using var app = await CreateServerAsync();
        using var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/itineraries/mine")).StatusCode);

        foreach (var email in new[] { "operator@example.invalid", "tourist@example.invalid" })
        {
            var login = await client.PostAsJsonAsync("/api/session", new { email, password = Password });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", Assert.Single(login.Headers.GetValues("Set-Cookie")).Split(';')[0]);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await client.GetAsync("/api/itineraries/mine")).StatusCode);
        }

        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", "gyi.session=forged");
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/itineraries/mine")).StatusCode);
    }

    [Fact]
    public async Task ProductionCookieRequiresHttps()
    {
        await using var app = await CreateServerAsync(isDevelopment: false);
        using var client = app.GetTestClient();
        var login = await client.PostAsJsonAsync("/api/session",
            new { email = "editor@example.invalid", password = Password });
        Assert.Contains("secure", Assert.Single(login.Headers.GetValues("Set-Cookie")),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SessionExpiresAfterOneHourWithoutSliding()
    {
        var clock = new TestClock();
        await using var app = await CreateServerAsync(clock: clock);
        using var client = app.GetTestClient();
        var login = await client.PostAsJsonAsync("/api/session",
            new { email = "editor@example.invalid", password = Password });
        client.DefaultRequestHeaders.Add("Cookie", Assert.Single(login.Headers.GetValues("Set-Cookie")).Split(';')[0]);

        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/session")).StatusCode);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).StatusCode);
    }

    private static async Task<WebApplication> CreateServerAsync(bool isDevelopment = true, TimeProvider? clock = null)
    {
        var hasher = new PasswordHasher<UserAccount>();
        UserAccount MakeUser(string email, string role)
        {
            var user = new UserAccount(Guid.NewGuid(), email, "", role);
            return user with { PasswordHash = hasher.HashPassword(user, Password) };
        }
        var users = new FakeUsers(
            MakeUser("editor@example.invalid", "Editor"),
            MakeUser("operator@example.invalid", "EconomicOperator"),
            MakeUser("tourist@example.invalid", "Tourist"));

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<IUserStore>(users);
        builder.Services.AddSingleton<IPasswordHasher<UserAccount>>(hasher);
        builder.Services.AddSingleton<SecurityManager>();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                SessionCookie.Configure(options, isDevelopment);
                if (clock is not null) options.TimeProvider = clock;
            });
        builder.Services.AddAuthorization();
        builder.Services.AddControllers().AddApplicationPart(typeof(SessionController).Assembly);
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan amount) => now = now.Add(amount);
    }

    private sealed class FakeUsers(params UserAccount[] users) : IUserStore
    {
        public Task<UserAccount?> FindByEmailAsync(string email, CancellationToken ct) =>
            Task.FromResult(users.FirstOrDefault(user =>
                string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase)));

        public Task<Guid?> CreateAsync(
            string firstName, string lastName, string email, string passwordHash, string role, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
