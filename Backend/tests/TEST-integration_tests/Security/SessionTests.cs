using System.Net;
using System.Text;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>
/// HTTP sessions, independent cookies, and authorization through the real ASP.NET Core pipeline.
/// </summary>
[TestClass]
public sealed class SessionTests : ApiTest
{
    private const string Missing = "00000000-0000-0000-0000-000000000001";

    /// <summary>
    /// Checks the cookie name and attributes and compares the authenticated identity with the corresponding
    /// persisted demo user.
    /// </summary>
    [TestMethod]
    [DataRow("editor", "Editor", "editor-demo@gyi.invalid")]
    [DataRow("editor2", "Editor", "editor2-demo@gyi.invalid")]
    [DataRow("economicoperator", "EconomicOperator", "economicoperator-demo@gyi.invalid")]
    [DataRow("economicoperator2", "EconomicOperator", "economicoperator2-demo@gyi.invalid")]
    public async Task LoginIssuesACookieForThePersistedIdentity(string username, string role, string email)
    {
        var client = NewClient();
        using var login = await RequestAsync(client, HttpMethod.Post, Session, new DemoCredentials(username, username));
        await AssertStatusAsync(login, HttpStatusCode.OK);
        var cookie = login.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant();
        StringAssert.StartsWith(cookie, "gyi.editor=");
        StringAssert.Contains(cookie, "httponly");
        StringAssert.Contains(cookie, "samesite=strict");

        var identity = await GetAsync<Identity>(client, Session);
        var user = await ScalarAsync<Guid>("SELECT id FROM fyi.users WHERE email = @email", ("email", email));
        Assert.AreEqual(new Identity(user, role), identity);
    }

    /// <summary>
    /// Exercises unknown accounts and incorrect credentials and verifies that the client stays
    /// unauthenticated.
    /// </summary>
    [TestMethod]
    [DataRow("editor", "editor2")]
    [DataRow("editor2", "editor")]
    [DataRow("economicoperator", "editor")]
    [DataRow("Editor", "editor")]
    [DataRow("tourist", "tourist")]
    [DataRow("", "")]
    [DataRow(null, "editor")]
    [DataRow("editor", null)]
    public async Task InvalidCredentialsDoNotCreateASession(string? username, string? password)
    {
        var client = NewClient();
        using var response = await RequestAsync(client, HttpMethod.Post, Session, new DemoCredentials(username, password));
        await AssertStatusAsync(response, HttpStatusCode.Unauthorized);
        Assert.IsFalse(response.Headers.Contains("Set-Cookie"));
        await ExpectAsync(client, HttpMethod.Get, Session, HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Checks the session cache header and repeats logout to verify that the same client loses access to
    /// protected routes.
    /// </summary>
    [TestMethod]
    public async Task SessionResponsesAreNotCachedAndLogoutClearsTheCookie()
    {
        var client = await LoginAsync();
        using var current = await client.GetAsync(Session);
        await AssertStatusAsync(current, HttpStatusCode.OK);
        Assert.IsTrue(current.Headers.CacheControl is { NoStore: true });

        await ExpectAsync(client, HttpMethod.Delete, Session, HttpStatusCode.NoContent);
        await ExpectAsync(client, HttpMethod.Get, Session, HttpStatusCode.Unauthorized);
        await ExpectAsync(client, HttpMethod.Get, Catalog, HttpStatusCode.Unauthorized);
        await ExpectAsync(client, HttpMethod.Delete, Session, HttpStatusCode.NoContent);
    }

    /// <summary>
    /// Uses independent cookie containers for two editors and a guest to verify that clearing one session
    /// leaves the other signed in.
    /// </summary>
    [TestMethod]
    public async Task CookiesInOneClientDoNotAuthenticateAnother()
    {
        var first = await LoginAsync();
        var second = await LoginAsync("editor2");
        Assert.AreNotEqual((await GetAsync<Identity>(first, Session)).Id, (await GetAsync<Identity>(second, Session)).Id);
        await ExpectAsync(NewClient(), HttpMethod.Get, Session, HttpStatusCode.Unauthorized);
        await ExpectAsync(first, HttpMethod.Delete, Session, HttpStatusCode.NoContent);
        await ExpectAsync(second, HttpMethod.Get, Session, HttpStatusCode.OK);
    }

    /// <summary>
    /// Sends malformed JSON and an unsupported media type through MVC to exercise errors before
    /// authentication can issue a cookie.
    /// </summary>
    [TestMethod]
    [DataRow("application/json", "{", 400)]
    [DataRow("text/plain", "editor:editor", 415)]
    public async Task TheRealHttpPipelineRejectsInvalidRequestBodies(string contentType, string body, int expected)
    {
        using var content = new StringContent(body, Encoding.UTF8, contentType);
        using var response = await NewClient().PostAsync(Session, content);
        await AssertStatusAsync(response, (HttpStatusCode)expected);
    }

    /// <summary>
    /// Exercises every protected route with a guest and the wrong authenticated role and checks the
    /// corresponding status without a redirect.
    /// </summary>
    [TestMethod]
    [DataRow("GET", Catalog, "economicoperator")]
    [DataRow("POST", Catalog, "economicoperator")]
    [DataRow("GET", Catalog + "/fixed", "economicoperator")]
    [DataRow("GET", Itineraries + "/mine", "economicoperator")]
    [DataRow("POST", Itineraries, "economicoperator")]
    [DataRow("GET", Itineraries + "/" + Missing, "economicoperator")]
    [DataRow("PUT", Itineraries + "/" + Missing, "economicoperator")]
    [DataRow("DELETE", Itineraries + "/" + Missing, "economicoperator")]
    [DataRow("PUT", Itineraries + "/" + Missing + "/stops", "economicoperator")]
    [DataRow("PUT", Itineraries + "/" + Missing + "/revision", "economicoperator")]
    [DataRow("PUT", Itineraries + "/" + Missing + "/confirm", "economicoperator")]
    [DataRow("PUT", Itineraries + "/" + Missing + "/participation", "economicoperator")]
    [DataRow("GET", Proposals + "/itinerary/" + Missing, "economicoperator")]
    [DataRow("PUT", Proposals + "/itinerary/" + Missing + "/" + Missing, "economicoperator")]
    [DataRow("DELETE", Proposals + "/itinerary/" + Missing + "/" + Missing, "economicoperator")]
    [DataRow("GET", Proposals + "/open", "editor")]
    [DataRow("GET", Proposals + "/mine", "editor")]
    [DataRow("POST", Proposals, "editor")]
    [DataRow("POST", Proposals + "/mine/" + Missing + "/resubmit", "editor")]
    [DataRow("PUT", Proposals + "/mine/" + Missing, "editor")]
    [DataRow("DELETE", Proposals + "/mine/" + Missing, "editor")]
    [DataRow("GET", Proposals + "/mine/" + Missing + "/history", "editor")]
    [DataRow("GET", Inbox, "editor")]
    [DataRow("PUT", Inbox + "/settings", "editor")]
    [DataRow("PUT", Inbox + "/" + Missing + "/read", "editor")]
    [DataRow("PUT", ActivityCaps + "/60121", "editor")]
    [DataRow("DELETE", ActivityCaps + "/60121", "editor")]
    public async Task RestrictedRoutesRequireTheCorrectRole(string verb, string path, string wrongAccount)
    {
        var method = new HttpMethod(verb);
        using var anonymous = await RequestAsync(NewClient(), method, path);
        await AssertStatusAsync(anonymous, HttpStatusCode.Unauthorized);
        Assert.IsNull(anonymous.Headers.Location);

        using var wrongRole = await RequestAsync(await LoginAsync(wrongAccount), method, path);
        await AssertStatusAsync(wrongRole, HttpStatusCode.Forbidden);
        Assert.IsNull(wrongRole.Headers.Location);
    }

    /// <summary>
    /// Requests the same confirmed route as a tourist, editor, and operator to verify that the public route
    /// remains available in each session.
    /// </summary>
    [TestMethod]
    public async Task ThePublicCatalogIsAccessibleWithOrWithoutASession()
    {
        var editor = await LoginAsync();
        var id = await CreateItineraryAsync(editor, await CreateStopsAsync(editor), publish: true);
        foreach (var client in new[] { NewClient(), editor, await LoginAsync("economicoperator") })
        {
            Assert.AreEqual(id, (await GetAsync<ItinerarySummary[]>(client, Public)).Single().Id);
            Assert.AreEqual(id, (await GetAsync<ItineraryDetail>(client, $"{Public}/{id}")).Id);
        }
    }
}
