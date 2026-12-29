using System.Security.Claims;
using System.Text.Json;
using FYI.Application;
using FYI.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using static tests.WebFixture;

namespace tests.Controllers;

/// <summary>
/// The controller's session payloads, cache policy, and calls to the cookie authentication service.
/// </summary>
[TestClass]
public sealed class SessionControllerTests
{
    /// <summary>Captures the authentication scheme and principal when an action runs outside the server.</summary>
    private sealed class CookieCalls : IAuthenticationService
    {
        internal ClaimsPrincipal? Principal { get; private set; }
        internal string? SignedOut { get; private set; }

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties)
        {
            Assert.AreEqual(CookieAuthenticationDefaults.AuthenticationScheme, scheme);
            Principal = principal;
            return Task.CompletedTask;
        }

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties)
        {
            SignedOut = scheme;
            return Task.CompletedTask;
        }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => throw new NotSupportedException();
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }

    /// <summary>
    /// Compares the role and identifier passed to the cookie service with the session payload returned to the
    /// caller.
    /// </summary>
    [TestMethod]
    [DataRow("editor", SecurityManager.EditorRole)]
    [DataRow("editor2", SecurityManager.EditorRole)]
    [DataRow("economicoperator", SecurityManager.OperatorRole)]
    public async Task LoginIssuesCookieForTheCorrectIdentity(string username, string role)
    {
        var calls = new CookieCalls();
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(calls).BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        var controller = Attach(new SessionController(CreateSecurityManager(ctx)), ctx);
        var result = await controller.Login(new(username, username));

        Status(result, 200);
        Assert.IsNotNull(calls.Principal);
        Assert.IsTrue(calls.Principal.IsInRole(role));
        var payload = JsonSerializer.SerializeToElement(((OkObjectResult)result).Value);
        Assert.AreEqual(role, payload.GetProperty("role").GetString());
        Assert.AreEqual(calls.Principal.FindFirstValue(ClaimTypes.NameIdentifier), payload.GetProperty("id").GetString());
    }

    /// <summary>
    /// Checks that invalid credentials return 401 without requesting cookie sign-in.
    /// </summary>
    [TestMethod]
    [DataRow("editor", "incorrect")]
    [DataRow("economicoperator", "")]
    [DataRow("unknown", "unknown")]
    public async Task FailedLoginDoesNotIssueAnyCookie(string username, string password)
    {
        var calls = new CookieCalls();
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(calls).BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        Status(await Attach(new SessionController(CreateSecurityManager(ctx)), ctx).Login(new(username, password)), 401);
        Assert.IsNull(calls.Principal);
    }

    /// <summary>
    /// Checks that logout delegates to the cookie scheme used for sign-in and returns an empty success
    /// response.
    /// </summary>
    [TestMethod]
    public async Task LogoutClearsTheApplicationCookie()
    {
        var calls = new CookieCalls();
        using var services = new ServiceCollection().AddSingleton<IAuthenticationService>(calls).BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        Status(await Attach(new SessionController(CreateSecurityManager(ctx)), ctx).Logout(), 204);
        Assert.AreEqual(CookieAuthenticationDefaults.AuthenticationScheme, calls.SignedOut);
    }

    /// <summary>
    /// Checks the authorization and cache attributes and that the current session returns the authenticated
    /// actor's claims.
    /// </summary>
    [TestMethod]
    public void CurrentSessionIsAuthenticatedAndCannotBeCached()
    {
        var action = typeof(SessionController).GetMethod(nameof(SessionController.Current))!;
        Assert.IsTrue(action.IsDefined(typeof(AuthorizeAttribute), false));
        var cache = (ResponseCacheAttribute?)Attribute.GetCustomAttribute(action, typeof(ResponseCacheAttribute));
        Assert.IsNotNull(cache);
        Assert.IsTrue(cache.NoStore);
        Assert.AreEqual(ResponseCacheLocation.None, cache.Location);
        var ctx = Context(SecurityManager.OperatorRole, Actor.ToString());
        var response = (OkObjectResult)Attach(new SessionController(CreateSecurityManager(ctx)), ctx).Current();
        var identity = JsonSerializer.SerializeToElement(response.Value);
        Assert.AreEqual(Actor, identity.GetProperty("id").GetGuid());
        Assert.AreEqual(SecurityManager.OperatorRole, identity.GetProperty("role").GetString());
    }
}
