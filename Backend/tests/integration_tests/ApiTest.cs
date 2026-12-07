using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;

// One fixture database is reset before each case. Concurrent tests would reset each other's data.
[assembly: DoNotParallelize]

namespace FYI.IntegrationTests;

/// <summary>Owns the PostgreSQL container and live API for the duration of this MSTest assembly.</summary>
[TestClass]
public sealed class IntegrationSuite
{
    /// <summary>The environment shared by the sequential integration cases.</summary>
    internal static IntegrationEnvironment Environment { get; private set; } = null!;

    /// <summary>Waits for the database and HTTP listener before any case can start.</summary>
    /// <param name="context">MSTest assembly initialization context.</param>
    [AssemblyInitialize]
    public static async Task Start(TestContext context) => Environment = await IntegrationEnvironment.StartAsync();

    /// <summary>Releases the fixture resources if initialization completed.</summary>
    [AssemblyCleanup]
    public static async Task Stop()
    {
        if (Environment is not null) await Environment.DisposeAsync();
    }
}

/// <summary>Builds independent HTTP sessions and valid test data for the real API.</summary>
/// <remarks>
/// Scenarios arrange ordinary data through HTTP. SQL helpers allow tests to seed legacy rows or
/// verify persistence details, such as audit fields, that the API omits.
/// </remarks>
public abstract class ApiTest
{
    protected const string Session = "/api/session";
    protected const string Catalog = "/api/stops";
    protected const string Itineraries = "/api/itineraries";
    protected const string Public = Itineraries + "/public";
    protected const string Proposals = "/api/economic-stops";
    protected const string Inbox = Proposals + "/notifications";
    protected const string ActivityCaps = Proposals + "/activity-caps";

    /// <summary>A valid set of editorial fields shared by the draft builders.</summary>
    protected static readonly ItineraryFields Editorial = new("Borghi e musei", "Arte",
        "Una passeggiata tra i musei", "Marche");

    private readonly List<HttpClient> clients = [];

    /// <summary>Resets scenario data while preserving the identities provisioned at startup.</summary>
    [TestInitialize]
    public Task ResetDatabase() => IntegrationSuite.Environment.ResetAsync();

    /// <summary>Disposes the HTTP clients and handlers allocated for the current case.</summary>
    [TestCleanup]
    public void CloseSessions()
    {
        foreach (var client in clients) client.Dispose();
    }

    /// <summary>Creates an anonymous loopback client with its own cookies and direct access to response statuses.</summary>
    protected HttpClient NewClient()
    {
        var client = new HttpClient(new HttpClientHandler
        {
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = false,
            UseProxy = false
        })
        {
            BaseAddress = IntegrationSuite.Environment.Address,
            Timeout = TimeSpan.FromSeconds(12)
        };
        clients.Add(client);
        return client;
    }

    /// <summary>Signs in a fresh client using the demo password configured by the fixture.</summary>
    /// <param name="username">The editor, second editor, or economic operator demo account.</param>
    /// <returns>An HTTP client that retains the authentication cookie for subsequent requests.</returns>
    protected async Task<HttpClient> LoginAsync(string username = "editor")
    {
        var client = NewClient();
        await ExpectAsync(client, HttpMethod.Post, Session, HttpStatusCode.OK, new DemoCredentials(username, username));
        return client;
    }

    /// <summary>Reads a successful JSON response using the client's current session.</summary>
    protected static Task<T> GetAsync<T>(HttpClient client, string path) =>
        SendAsync<T>(client, HttpMethod.Get, path);

    /// <summary>Checks the status and deserializes a JSON success or problem response.</summary>
    /// <typeparam name="T">The expected response body type.</typeparam>
    /// <param name="client">The session that sends the request.</param>
    /// <param name="method">The HTTP verb.</param>
    /// <param name="path">An API path beneath the test listener.</param>
    /// <param name="body">The optional payload serialized as JSON.</param>
    /// <param name="expected">The required HTTP response status.</param>
    protected static async Task<T> SendAsync<T>(HttpClient client, HttpMethod method, string path,
        object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await RequestAsync(client, method, path, body);
        await AssertStatusAsync(response, expected);
        var value = await response.Content.ReadFromJsonAsync<T>();
        Assert.IsNotNull(value, $"{method} {path} returned an empty JSON body.");
        return value;
    }

    /// <summary>Checks a response status when the scenario needs no parsed response body.</summary>
    protected static async Task ExpectAsync(HttpClient client, HttpMethod method, string path,
        HttpStatusCode expected, object? body = null)
    {
        using var response = await RequestAsync(client, method, path, body);
        await AssertStatusAsync(response, expected);
    }

    /// <summary>Sends a request when a test needs the raw response, its headers, or the result of concurrent writes.</summary>
    /// <returns>The HTTP response. The caller disposes it after inspection.</returns>
    protected static async Task<HttpResponseMessage> RequestAsync(HttpClient client, HttpMethod method,
        string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    /// <summary>Includes the method, URL, and response body in diagnostics when a status differs.</summary>
    protected static async Task AssertStatusAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode == expected) return;

        Assert.AreEqual(expected, response.StatusCode,
            $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: " +
            await response.Content.ReadAsStringAsync());
    }

    /// <summary>Checks for the exact request field key in an MVC validation problem.</summary>
    protected static void HasError(JsonElement problem, string field)
    {
        var errors = problem.GetProperty("errors");
        Assert.IsTrue(errors.TryGetProperty(field, out _), $"Expected an error for {field} in {errors}.");
    }

    /// <summary>Converts a data row's string to a culture-independent decimal while preserving missing values.</summary>
    protected static decimal? ParseOptionalDecimal(string? value) =>
        value is null ? null : decimal.Parse(value, CultureInfo.InvariantCulture);

    /// <summary>Builds a valid fixed stop with a predictable name and coordinates derived from its index.</summary>
    protected static DraftStopDetails StopInput(int index = 1, string cap = "60121") =>
        new($"Tappa {index}", $"Visita {index}", 43.5m + index / 100m, 13.4m + index / 100m,
            cap, 0, "Ancona", "AN", null);

    /// <summary>Creates a shared catalog stop through the editor API and returns the persisted response.</summary>
    protected static Task<Stop> CreateStopAsync(HttpClient editor, DraftStopDetails input) =>
        SendAsync<Stop>(editor, HttpMethod.Post, Catalog, input, HttpStatusCode.Created);

    /// <summary>Creates ordered catalog stops using the supplied CAPs or three default CAPs.</summary>
    protected static async Task<Guid[]> CreateStopsAsync(HttpClient editor, params string[] caps)
    {
        if (caps.Length == 0) caps = ["60121", "60122", "60123"];
        var ids = new Guid[caps.Length];
        for (var index = 0; index < caps.Length; index++)
        {
            ids[index] = (await CreateStopAsync(editor, StopInput(index + 1, caps[index]))).Id;
        }
        return ids;
    }

    /// <summary>Represents existing stop IDs as an ordered selection for update and revision requests.</summary>
    protected static DraftStopChange[] Selection(params Guid[] ids) =>
        ids.Select(id => new DraftStopChange(id, null)).ToArray();

    /// <summary>Builds a draft payload and supports omitting the participation settings to test API defaults.</summary>
    protected static CreateDraft Draft(Guid[] stops, bool? open = null, string? title = null) =>
        new(title ?? Editorial.Title, Editorial.Theme, Editorial.Description, Editorial.GeographicArea,
            stops, null, open.HasValue ? new ParticipationInput(open) : null);

    /// <summary>Creates a pending itinerary through HTTP and optionally publishes it on the same ID.</summary>
    protected static async Task<Guid> CreateItineraryAsync(
        HttpClient editor, Guid[] stops, bool open = false, bool publish = false, string? title = null)
    {
        var draft = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            Draft(stops, open, title), HttpStatusCode.Created);
        Assert.AreEqual(ItineraryStatus.Pending, draft.Status);
        if (publish) await PublishAsync(editor, draft.Id);
        return draft.Id;
    }

    /// <summary>Confirms a fixture draft and requires a successful empty response.</summary>
    protected static Task PublishAsync(HttpClient editor, Guid id) =>
        ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/confirm", HttpStatusCode.NoContent);

    /// <summary>Changes economic participation for a confirmed fixture route through its owner.</summary>
    protected static Task SetParticipationAsync(HttpClient editor, Guid id, bool open) =>
        ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/participation",
            HttpStatusCode.NoContent, new ParticipationInput(open));

    /// <summary>Builds a valid priced experience payload for the chosen directed segment.</summary>
    protected static ProposeEconomicStop Experience(Guid itinerary, Guid departure, Guid arrival, string name = "Degustazione") =>
        new(itinerary, departure, arrival, name, "Visita con assaggi", 43.525m, 13.425m, 12.50m);

    /// <summary>Publishes a route with two segments and returns independent editor and operator sessions.</summary>
    protected async Task<(HttpClient Editor, HttpClient Operator, Guid Itinerary, Guid[] Stops)> CreateOpenRouteAsync()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, open: true, publish: true);
        return (editor, await LoginAsync("economicoperator"), id, stops);
    }

    /// <summary>Seeds a second persisted operator for cross-owner tests, using the existing operator role.</summary>
    protected static Task<Guid> InsertOtherOperatorAsync() => ScalarAsync<Guid>("""
        INSERT INTO fyi.users (firstname, lastname, email, password, role_id)
        SELECT 'Altro', 'Operatore', 'other@gyi.invalid', '!', role_id FROM fyi.users
        WHERE email = 'economicoperator-demo@gyi.invalid'
        RETURNING id
        """);

    /// <summary>Submits an experience, checks its initial pending status, and extracts the proposal ID.</summary>
    protected static async Task<Guid> SubmitAsync(HttpClient economicOperator, ProposeEconomicStop stop)
    {
        var response = await SendAsync<JsonElement>(economicOperator, HttpMethod.Post, Proposals,
            stop, HttpStatusCode.Created);
        Assert.AreEqual("pending", response.GetProperty("status").GetString());
        return response.GetProperty("id").GetGuid();
    }

    /// <summary>Selects the editor's route-scoped list or the action on one proposal within that route.</summary>
    protected static string ReviewPath(Guid itinerary, Guid? proposal = null) =>
        proposal.HasValue ? $"{Proposals}/itinerary/{itinerary}/{proposal}" : $"{Proposals}/itinerary/{itinerary}";

    /// <summary>Applies an editorial decision through the API using an optional explicit proposal revision.</summary>
    protected static Task ReviewAsync(HttpClient editor, Guid itinerary, Guid proposal, bool approve = true,
        string? reason = null, int? revision = null) =>
        ExpectAsync(editor, HttpMethod.Put, ReviewPath(itinerary, proposal), HttpStatusCode.NoContent,
            new ReviewEconomicStop(approve, reason, revision));

    /// <summary>Creates a parameterized command on the isolated fixture database.</summary>
    protected static NpgsqlCommand Sql(string statement, params (string Key, object Value)[] parameters)
    {
        var command = IntegrationSuite.Environment.Database.CreateCommand(statement);
        foreach (var (key, value) in parameters) command.Parameters.AddWithValue(key, value);
        return command;
    }

    /// <summary>Reads one typed value from SQL for assertions about persisted state.</summary>
    protected static async Task<T> ScalarAsync<T>(string statement, params (string Key, object Value)[] parameters)
    {
        await using var command = Sql(statement, parameters);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Applies a database fixture change, such as inserting state left by an older application version.</summary>
    protected static async Task ExecuteAsync(string statement, params (string Key, object Value)[] parameters)
    {
        await using var command = Sql(statement, parameters);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>The ID and role returned by the session endpoint.</summary>
    protected sealed record Identity(Guid Id, string Role);
}
