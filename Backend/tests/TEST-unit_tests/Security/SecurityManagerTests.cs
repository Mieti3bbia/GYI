using System.Security.Claims;
using FYI.Application;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;

namespace tests.Security;

/// <summary>
/// Demo credential handling and extraction of role-scoped actors from a request context.
/// </summary>
[TestClass]
public sealed class SecurityManagerTests
{
    /// <summary>
    /// Checks the stable demo user IDs, distinct roles, and the cookie authentication type issued for each
    /// account.
    /// </summary>
    [TestMethod]
    [DataRow("editor", SecurityManager.EditorRole, "f0820e61-db30-478b-a0b1-8870abc7e00e")]
    [DataRow("editor2", SecurityManager.EditorRole, "981e71da-fa50-4fa2-b74f-5736f14645a1")]
    [DataRow("economicoperator", SecurityManager.OperatorRole, "a2cca7ee-b6ae-447a-b250-881fea990ffc")]
    [DataRow("economicoperator2", SecurityManager.OperatorRole, "83a9ba4a-b8a4-4156-9d49-a1a225baab04")]
    public void AuthenticatesDistinctDemoAccounts(string username, string role, string id)
    {
        var user = WebFixture.CreateSecurityManager().Authenticate(username, username);
        Assert.IsNotNull(user);
        Assert.IsTrue(user.IsInRole(role));
        Assert.AreEqual(id, user.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.AreEqual(CookieAuthenticationDefaults.AuthenticationScheme, user.Identity?.AuthenticationType);
    }

    /// <summary>
    /// Covers invalid credential pairs, case sensitivity, whitespace, and unknown accounts without starting a
    /// session.
    /// </summary>
    [TestMethod]
    [DataRow(null, null)]
    [DataRow("", "")]
    [DataRow("Editor", "Editor")]
    [DataRow("editor", null)]
    [DataRow("editor", "editor2")]
    [DataRow("economicoperator", "editor")]
    [DataRow("economicoperator2", "economicoperator")]
    [DataRow("editor2 ", "editor2")]
    [DataRow("anonymous", "anonymous")]
    public void RejectsUnknownAccountsOrWrongPasswords(string? username, string? password) =>
        Assert.IsNull(WebFixture.CreateSecurityManager().Authenticate(username, password));

    [TestMethod]
    public void DockerUsesTheConfiguredDemoCredentials()
    {
        var manager = WebFixture.CreateSecurityManager(environment: "Docker",
            settings: new Dictionary<string, string?> { ["Demo:OperatorPassword"] = "configured" });
        Assert.IsNull(manager.Authenticate("economicoperator", "economicoperator"));
        Assert.IsTrue(manager.Authenticate("economicoperator", "configured")!.IsInRole(SecurityManager.OperatorRole));
    }

    /// <summary>Demo login is unavailable outside the two local environments.</summary>
    [TestMethod]
    [DataRow("Production")]
    [DataRow("Staging")]
    [DataRow("Testing")]
    public void DemoCredentialsAreLocalOnly(string environment) =>
        Assert.IsNull(WebFixture.CreateSecurityManager(environment: environment).Authenticate("editor", "editor"));

    /// <summary>
    /// Checks that each configured account password takes precedence over its demo default.
    /// </summary>
    [TestMethod]
    [DataRow("editor", "Demo:EditorPassword")]
    [DataRow("editor2", "Demo:Editor2Password")]
    [DataRow("economicoperator", "Demo:OperatorPassword")]
    [DataRow("economicoperator2", "Demo:Operator2Password")]
    public void ConfiguredPasswordReplacesTheDefault(string username, string key)
    {
        var manager = WebFixture.CreateSecurityManager(settings: new Dictionary<string, string?> { [key] = "test-override" });
        Assert.IsNull(manager.Authenticate(username, username));
        Assert.IsNotNull(manager.Authenticate(username, "test-override"));
    }

    /// <summary>
    /// Checks the allowed actor lookup and the denial of the other role for the same request identity.
    /// </summary>
    [TestMethod]
    [DataRow(SecurityManager.EditorRole, true)]
    [DataRow(SecurityManager.OperatorRole, false)]
    public void ResolvesTheActorOnlyForTheRightRole(string role, bool editor)
    {
        var manager = WebFixture.CreateSecurityManager(WebFixture.Context(role, WebFixture.Actor.ToString()));
        Assert.AreEqual(WebFixture.Actor, editor ? manager.AuthorizeEditor() : manager.AuthorizeOperator());
        Assert.ThrowsExactly<UnauthorizedAccessException>(() =>
        {
            _ = editor ? manager.AuthorizeOperator() : manager.AuthorizeEditor();
        });
    }

    /// <summary>
    /// Exercises invalid identifier claims on a principal with the correct editor role.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("not-a-guid")]
    public void RejectsMissingOrMalformedActorIdentifiers(string? id)
    {
        var manager = WebFixture.CreateSecurityManager(WebFixture.Context(SecurityManager.EditorRole, id));
        Assert.ThrowsExactly<UnauthorizedAccessException>(() => manager.AuthorizeEditor());
    }

    /// <summary>
    /// Checks the authorization failure for both an anonymous principal and a missing HTTP context.
    /// </summary>
    [TestMethod]
    public void RejectsAnonymousContextAndAbsentContext()
    {
        Assert.ThrowsExactly<UnauthorizedAccessException>(() => WebFixture.CreateSecurityManager(new DefaultHttpContext()).AuthorizeEditor());
        Assert.ThrowsExactly<UnauthorizedAccessException>(() => WebFixture.CreateSecurityManager().AuthorizeOperator());
    }
}
