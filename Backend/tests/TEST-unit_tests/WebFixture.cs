using System.Security.Claims;
using FYI.Application;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace tests;

/// <summary>Provides in-memory MVC contexts, scoped identities, and assertions for direct controller tests.</summary>
internal static class WebFixture
{
    // MVC supplies ProblemDetails and object validation for the synthetic request contexts.
    private static readonly ServiceProvider Services = new ServiceCollection()
        .AddLogging().AddControllers().Services.BuildServiceProvider();

    // Distinct IDs make the expected actor and each resource argument independently verifiable.
    internal static readonly Guid Actor = new("11111111-1111-1111-1111-111111111111");
    internal static readonly Guid Route = new("22222222-2222-2222-2222-222222222222");
    internal static readonly Guid Departure = new("33333333-3333-3333-3333-333333333333");
    internal static readonly Guid Arrival = new("44444444-4444-4444-4444-444444444444");
    internal static readonly Guid Proposal = new("55555555-5555-5555-5555-555555555555");

    /// <summary>Creates a fresh request with the requested claims or an anonymous principal.</summary>
    /// <param name="role">The role claim, or <see langword="null"/> for an anonymous request.</param>
    /// <param name="id">The optional identifier claim, including malformed values for authorization tests.</param>
    internal static DefaultHttpContext Context(string? role = null, string? id = null)
    {
        var context = new DefaultHttpContext { RequestServices = Services };
        if (role is not null)
        {
            var claims = new List<Claim> { new(ClaimTypes.Role, role) };
            if (id is not null) claims.Add(new Claim(ClaimTypes.NameIdentifier, id));
            context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        }
        return context;
    }

    /// <summary>Builds the real security manager with a synthetic environment, request, and optional configuration values.</summary>
    internal static SecurityManager CreateSecurityManager(HttpContext? context = null, string environment = "Development",
        IDictionary<string, string?>? settings = null) =>
        new(new TestEnvironment { EnvironmentName = environment },
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build(),
            new TestContextAccessor { HttpContext = context });

    /// <summary>Isolates one test's synthetic request from other cases running in parallel.</summary>
    private sealed class TestContextAccessor : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    /// <summary>Supplies the environment name used by the demo security rules without a web host.</summary>
    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = "";
        public string WebRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    /// <summary>Attaches the request so controller helpers can resolve MVC services and claims.</summary>
    internal static T Attach<T>(T controller, HttpContext context) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = context };
        return controller;
    }

    /// <summary>Asserts an HTTP status on a controller result before an action executor serializes it.</summary>
    internal static void Status(IActionResult? result, int expected)
    {
        Assert.IsInstanceOfType<Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult>(result);
        Assert.AreEqual(expected, ((Microsoft.AspNetCore.Mvc.Infrastructure.IStatusCodeActionResult)result!).StatusCode);
    }

    /// <summary>Asserts a 400 response with exactly the expected field keys and a message for each key.</summary>
    internal static void Validation(IActionResult? result, params string[] fields)
    {
        Status(result, 400);
        var validation = (ValidationProblemDetails)((ObjectResult)result!).Value!;
        CollectionAssert.AreEquivalent(fields, validation.Errors.Keys.ToArray());
        Assert.IsTrue(validation.Errors.Values.All(messages => messages.Length > 0));
    }
}
