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
    private static readonly Guid DraftId = Guid.Parse("a4bbc2c8-f4e2-439f-aebe-200bb81bad51");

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

    [Fact]
    public async Task StopEndpointsValidateDataAndRestrictAccess()
    {
        await using var app = await CreateServerAsync();
        using var client = app.GetTestClient();
        var path = $"/api/itineraries/{DraftId}/stops";
        var valid = new { name = "Museo", description = "Descrizione", latitude = 90m, longitude = -180m };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(path, valid)).StatusCode);
        await LoginAsync(client, "tourist@example.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, valid)).StatusCode);

        await LoginAsync(client, "editor@example.invalid");
        var store = app.Services.GetRequiredService<FakeStops>();
        foreach (var invalid in new[]
        {
            new { name = "", description = "Descrizione", latitude = 0m, longitude = 0m },
            new { name = "Museo", description = " ", latitude = 0m, longitude = 0m },
            new { name = "Museo", description = "Descrizione", latitude = 90.01m, longitude = 0m },
            new { name = "Museo", description = "Descrizione", latitude = -90.01m, longitude = 0m },
            new { name = "Museo", description = "Descrizione", latitude = 0m, longitude = 180.01m },
            new { name = "Museo", description = "Descrizione", latitude = 0m, longitude = -180.01m }
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path, invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path,
            new { name = "Museo", description = "Descrizione", latitude = (decimal?)null, longitude = 0m })).StatusCode);
        Assert.Equal(0, store.CreateCalls);

        var created = await client.PostAsJsonAsync(path, valid);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var stop = await created.Content.ReadFromJsonAsync<FixedStop>();
        Assert.NotNull(stop);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"{path}/{stop.Id}",
            new { name = "Museo", description = "Descrizione", latitude = 0m, longitude = 181m })).StatusCode);
        var unchanged = await client.GetFromJsonAsync<FixedStop[]>(path);
        Assert.NotNull(unchanged);
        Assert.Equal(stop, Assert.Single(unchanged));
        var updated = await client.PutAsJsonAsync($"{path}/{stop.Id}",
            new { name = "Nuovo nome", description = "Nuova descrizione", latitude = -90m, longitude = 180m });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var list = await client.GetFromJsonAsync<FixedStop[]>(path);
        Assert.NotNull(list);
        Assert.Equal("Nuovo nome", Assert.Single(list).Name);

        await LoginAsync(client, "other-editor@example.invalid");
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(path, valid)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"{path}/{stop.Id}", valid)).StatusCode);
    }

    private static async Task LoginAsync(HttpClient client, string email)
    {
        client.DefaultRequestHeaders.Remove("Cookie");
        var response = await client.PostAsJsonAsync("/api/session", new { email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        client.DefaultRequestHeaders.Add("Cookie", Assert.Single(response.Headers.GetValues("Set-Cookie")).Split(';')[0]);
    }

    private static async Task<WebApplication> CreateServerAsync(bool isDevelopment = true, TimeProvider? clock = null)
    {
        var hasher = new PasswordHasher<UserAccount>();
        UserAccount MakeUser(string email, string role)
        {
            var user = new UserAccount(Guid.NewGuid(), email, "", role);
            return user with { PasswordHash = hasher.HashPassword(user, Password) };
        }
        var editor = MakeUser("editor@example.invalid", "Editor");
        var users = new FakeUsers(
            editor,
            MakeUser("other-editor@example.invalid", "Editor"),
            MakeUser("operator@example.invalid", "EconomicOperator"),
            MakeUser("tourist@example.invalid", "Tourist"));

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<IUserStore>(users);
        builder.Services.AddSingleton<IPasswordHasher<UserAccount>>(hasher);
        builder.Services.AddSingleton<SecurityManager>();
        builder.Services.AddSingleton(new FakeStops(editor.Id));
        builder.Services.AddSingleton<IStopStore>(services => services.GetRequiredService<FakeStops>());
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

    private sealed class FakeStops(Guid owner) : IStopStore
    {
        private readonly List<FixedStop> stops = [];
        public int CreateCalls { get; private set; }

        public Task<IReadOnlyList<FixedStop>?> ListAsync(Guid editor, Guid itinerary, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FixedStop>?>(editor == owner && itinerary == DraftId ? stops.ToArray() : null);

        public Task<FixedStop?> CreateAsync(Guid editor, Guid itinerary, StopInput input, CancellationToken ct)
        {
            CreateCalls++;
            if (editor != owner || itinerary != DraftId) return Task.FromResult<FixedStop?>(null);
            var stop = new FixedStop(Guid.NewGuid(), input.Name!, input.Description!,
                input.Latitude!.Value, input.Longitude!.Value);
            stops.Add(stop);
            return Task.FromResult<FixedStop?>(stop);
        }

        public Task<FixedStop?> UpdateAsync(Guid editor, Guid itinerary, Guid id, StopInput input, CancellationToken ct)
        {
            if (editor != owner || itinerary != DraftId) return Task.FromResult<FixedStop?>(null);
            var index = stops.FindIndex(stop => stop.Id == id);
            if (index < 0) return Task.FromResult<FixedStop?>(null);
            var updated = new FixedStop(id, input.Name!, input.Description!, input.Latitude!.Value, input.Longitude!.Value);
            stops[index] = updated;
            return Task.FromResult<FixedStop?>(updated);
        }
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
