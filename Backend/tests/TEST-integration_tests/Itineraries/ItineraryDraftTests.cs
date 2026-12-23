using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.IntegrationTests;

/// <summary>
/// Draft creation, ordered stop selection, metadata changes, and transactional writes through the editor API.
/// </summary>
[TestClass]
public sealed class ItineraryDraftTests : ApiTest
{
    /// <summary>
    /// Follows the creation response's location and checks that the pending route appears in the owner's
    /// catalog with the requested participation setting.
    /// </summary>
    [TestMethod]
    [DataRow(null, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task CreatingADraftReturnsItsPrivateLocation(bool? open, bool expectedOpen)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        using var created = await RequestAsync(editor, HttpMethod.Post, Itineraries, Draft(stops, open));
        await AssertStatusAsync(created, HttpStatusCode.Created);
        var summary = (await created.Content.ReadFromJsonAsync<ItinerarySummary>())!;
        var detail = await GetAsync<ItineraryDetail>(editor, created.Headers.Location!.ToString());

        Assert.AreEqual(summary.Id, detail.Id);
        Assert.AreEqual(ItineraryStatus.Pending, detail.Status);
        Assert.AreEqual(Editorial.Title, detail.Title);
        Assert.AreEqual(Editorial.Theme, detail.Theme);
        Assert.AreEqual(Editorial.Description, detail.Description);
        Assert.AreEqual(Editorial.GeographicArea, detail.GeographicArea);
        Assert.AreEqual(expectedOpen, detail.AcceptsEconomicStops);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
        Assert.AreEqual(summary, (await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine")).Single());
        await ExpectAsync(NewClient(), HttpMethod.Get, $"{Public}/{detail.Id}", HttpStatusCode.NotFound);
    }

    /// <summary>
    /// Varies required editorial fields and verifies that failed submissions leave the owner's catalog empty.
    /// </summary>
    [TestMethod]
    [DataRow("title", null)]
    [DataRow("title", "  ")]
    [DataRow("theme", null)]
    [DataRow("description", "Guida\0invalida")]
    [DataRow("geographicArea", "\t")]
    public async Task DraftsRequireEditorialFields(string field, string? value)
    {
        var editor = await LoginAsync();
        var draft = Draft(await CreateStopsAsync(editor));
        draft = field switch
        {
            "title" => draft with { Title = value },
            "theme" => draft with { Theme = null },
            "description" => draft with { Description = value },
            _ => draft with { GeographicArea = value }
        };
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries, draft, HttpStatusCode.BadRequest);

        HasError(problem, field);
        Assert.HasCount(0, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
    }

    /// <summary>
    /// Checks both zero- and one-stop submissions against the HTTP validation error and the itinerary table.
    /// </summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public async Task AShortDraftCannotBeCreated(int count)
    {
        var editor = await LoginAsync();
        var stops = (await CreateStopsAsync(editor))[..count];
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries, Draft(stops),
            HttpStatusCode.BadRequest);
        HasError(problem, "stopIds");
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary"));
    }

    /// <summary>
    /// Uses several malformed entries in a single request to check that validation identifies the exact array
    /// position of each error.
    /// </summary>
    [TestMethod]
    public async Task InvalidInlineStopsAreReportedAtTheirArrayPositions()
    {
        var editor = await LoginAsync();
        var draft = Draft([]) with
        {
            StopIds = null,
            Stops = [null, new(null, null), new(null, StopInput() with { Longitude = 181, Cap = "00000" })]
        };
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries, draft, HttpStatusCode.BadRequest);

        HasError(problem, "stops[0]");
        HasError(problem, "stops[1]");
        HasError(problem, "stops[2].longitude");
        HasError(problem, "stops[2].cap");
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.stop"));
    }

    /// <summary>
    /// Sends both the catalog ID list and full selection and checks that the API requires one unambiguous
    /// representation.
    /// </summary>
    [TestMethod]
    public async Task ARequestCannotMixTwoFormsOfStopSelection()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries,
            Draft(stops) with { Stops = Selection(stops) }, HttpStatusCode.BadRequest);

        HasError(problem, "stops");
        Assert.HasCount(0, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
    }

    /// <summary>
    /// Uses repeated IDs and missing or ineligible catalog stops to verify that failing a selection leaves
    /// both the itinerary and link tables empty.
    /// </summary>
    [TestMethod]
    [DataRow("repeat")]
    [DataRow("unknown")]
    [DataRow("not-fixed")]
    [DataRow("proposed")]
    public async Task UnavailableOrRepeatedStopsDoNotLeaveADraft(string problemKind)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        Guid[] selected = [stops[0], stops[1]];
        switch (problemKind)
        {
            case "repeat":
                selected[1] = stops[0];
                break;
            case "unknown":
                selected[1] = Guid.NewGuid();
                break;
            default:
                await ExecuteAsync("""
                    UPDATE fyi.stop SET is_fixed = @state <> 'not-fixed',
                        status = CASE WHEN @state = 'proposed' THEN 'Proposed' ELSE status END
                    WHERE id = @id
                    """, ("state", problemKind), ("id", selected[1]));
                break;
        }
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries, Draft(selected),
            HttpStatusCode.BadRequest);

        HasError(problem, "stopIds");
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary"));
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary_stops"));
    }

    /// <summary>
    /// Submits inline stops with equivalent names and coordinates to force a duplicate discovered inside the
    /// write transaction.
    /// </summary>
    [TestMethod]
    public async Task CreatingEquivalentInlineStopsRollsBackTheDraftAndBothStops()
    {
        var editor = await LoginAsync();
        var input = StopInput();
        var payload = Draft([]) with
        {
            StopIds = null,
            Stops = [new(null, input), new(null, input with { Name = $" {input.Name!.ToUpperInvariant()} " })]
        };
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries, payload, HttpStatusCode.BadRequest);

        HasError(problem, "stopIds");
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary"));
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.stop"));
    }

    /// <summary>
    /// Checks that both editors see only shared catalog stops and that the owning itinerary can still reorder
    /// and publish its own private stop.
    /// </summary>
    [TestMethod]
    public async Task AStopCreatedInsideADraftCannotBeUsedByAnotherItinerary()
    {
        var editor = await LoginAsync();
        var other = await LoginAsync("editor2");
        var stops = await CreateStopsAsync(editor);
        var draft = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            Draft([]) with { StopIds = null, Stops = [new(stops[0], null), new(null, StopInput(4))] },
            HttpStatusCode.Created);
        var detail = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{draft.Id}");
        var ownedStop = detail.Stops[1];
        Assert.AreEqual(StopInput(4).Latitude, ownedStop.Latitude);
        Assert.AreEqual(StopInput(4).Longitude, ownedStop.Longitude);

        foreach (var client in new[] { editor, other })
        {
            Assert.HasCount(stops.Length, await GetAsync<Stop[]>(client, Catalog));
            Assert.HasCount(stops.Length, await GetAsync<Stop[]>(client, Catalog + "/fixed"));
            var problem = await SendAsync<JsonElement>(client, HttpMethod.Post, Itineraries,
                Draft([stops[1], ownedStop.Id], title: "Altro percorso"), HttpStatusCode.BadRequest);
            HasError(problem, "stopIds");
        }
        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{draft.Id}/stops", HttpStatusCode.NoContent,
            new UpdateDraftStops([ownedStop.Id, stops[0]]));
        await PublishAsync(editor, draft.Id);
        var published = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{draft.Id}");
        CollectionAssert.AreEqual(new[] { ownedStop.Id, stops[0] }, published.Stops.Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Reads the rebuilt segments after replacing and shortening the sequence and verifies the removed shared
    /// stop remains in the catalog.
    /// </summary>
    [TestMethod]
    public async Task ReplacingDraftStopsUpdatesTheVisitOrderAndSegments()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops);
        Guid[] reordered = [stops[2], stops[0]];
        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/stops", HttpStatusCode.NoContent,
            new UpdateDraftStops(reordered));
        var detail = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");

        Assert.AreEqual(ItineraryStatus.Pending, detail.Status);
        CollectionAssert.AreEqual(reordered, detail.Stops.Select(stop => stop.Id).ToArray());
        Assert.AreEqual(new Segment(id, stops[2], stops[0], 1), detail.Segments.Single());
        Assert.HasCount(3, await GetAsync<Stop[]>(editor, Catalog + "/fixed"));
    }

    /// <summary>
    /// Exercises both update endpoints at zero and one stop and reads the prior visit sequence and title back
    /// after each rejection.
    /// </summary>
    [TestMethod]
    [DataRow(0, false)]
    [DataRow(1, false)]
    [DataRow(0, true)]
    [DataRow(1, true)]
    public async Task AShortenedDraftCannotBeSaved(int count, bool replaceOnlyStops)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops);
        var path = $"{Itineraries}/{id}";
        var requested = stops[..count];
        object input = replaceOnlyStops
            ? new UpdateDraftStops(requested)
            : new UpdateDraft("Nuovo percorso", Editorial.Theme, Editorial.Description, Editorial.GeographicArea,
                Selection(requested));
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Put,
            replaceOnlyStops ? path + "/stops" : path, input, HttpStatusCode.BadRequest);

        HasError(problem, "stopIds");
        var detail = await GetAsync<ItineraryDetail>(editor, path);
        Assert.AreEqual(Editorial.Title, detail.Title);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Replaces an inline stop while editing metadata to verify the abandoned private stop is removed from
    /// PostgreSQL.
    /// </summary>
    [TestMethod]
    public async Task EditingADraftReplacesItsMetadataAndDiscardsItsUnusedPrivateStop()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var draft = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            Draft([]) with { StopIds = null, Stops = [new(stops[0], null), new(null, StopInput(4))] },
            HttpStatusCode.Created);
        var path = $"{Itineraries}/{draft.Id}";
        var previous = await GetAsync<ItineraryDetail>(editor, path);
        var input = new UpdateDraft("Ville", ItineraryTheme.Naturalistico, "Giardini storici", "Lazio",
            [new(stops[1], null), new(null, StopInput(5))], new ParticipationInput(true));

        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.NoContent, input);
        var detail = await GetAsync<ItineraryDetail>(editor, path);

        Assert.AreEqual(input.Title, detail.Title);
        Assert.AreEqual(input.Theme, detail.Theme);
        Assert.AreEqual(input.Description, detail.Description);
        Assert.AreEqual(input.GeographicArea, detail.GeographicArea);
        Assert.IsTrue(detail.AcceptsEconomicStops);
        Assert.AreEqual(stops[1], detail.Stops[0].Id);
        Assert.AreEqual("Tappa 5", detail.Stops[1].Name);
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.stop WHERE id = @id",
            ("id", previous.Stops[1].Id)));
    }

    /// <summary>
    /// Attempts metadata and participation changes with an unknown stop to check that the original values and
    /// order remain visible.
    /// </summary>
    [TestMethod]
    public async Task UpdatingADraftWithUnavailableStopsRollsBackMetadataAndOrder()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops);
        var path = $"{Itineraries}/{id}";
        var invalid = new UpdateDraft("Titolo non salvato", ItineraryTheme.Naturalistico, "Descrizione nuova", "Lazio",
            Selection(stops[1], Guid.NewGuid()), new ParticipationInput(true));
        var response = await SendAsync<JsonElement>(editor, HttpMethod.Put, path, invalid, HttpStatusCode.BadRequest);

        HasError(response, "stopIds");
        var detail = await GetAsync<ItineraryDetail>(editor, path);
        Assert.AreEqual(Editorial.Title, detail.Title);
        Assert.AreEqual(Editorial.Theme, detail.Theme);
        Assert.IsFalse(detail.AcceptsEconomicStops);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Rejects the same title and visit sequence on create and update, across editors and publication states.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DuplicateItinerariesDoNotOverwriteEitherEditorsRoute(bool published)
    {
        var editor = await LoginAsync();
        var other = await LoginAsync("editor2");
        var stops = await CreateStopsAsync(editor);
        await CreateItineraryAsync(editor, stops, publish: published);
        var path = $"{Itineraries}/{await CreateItineraryAsync(other, stops, title: "Titolo distinto")}";

        var create = await SendAsync<JsonElement>(other, HttpMethod.Post, Itineraries,
            Draft(stops) with { Description = "Descrizione diversa" }, HttpStatusCode.Conflict);
        StringAssert.Contains(create.GetProperty("detail").GetString(), "nello stesso ordine");
        var update = await SendAsync<JsonElement>(other, HttpMethod.Put, path,
            new UpdateDraft(Editorial.Title, ItineraryTheme.Musicale, "Nuova descrizione", "Lazio", Selection(stops)),
            HttpStatusCode.Conflict);

        StringAssert.Contains(update.GetProperty("detail").GetString(), "nello stesso ordine");
        var detail = await GetAsync<ItineraryDetail>(other, path);
        Assert.AreEqual("Titolo distinto", detail.Title);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
        Assert.HasCount(1, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
        Assert.HasCount(1, await GetAsync<ItinerarySummary[]>(other, Itineraries + "/mine"));
    }

    /// <summary>
    /// Accepts the same title for different visits, then rejects a reorder that would create a duplicate.
    /// </summary>
    [TestMethod]
    public async Task AnExistingTitleIsAllowedWhenTheStopsOrTheirOrderDiffer()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        await CreateItineraryAsync(editor, stops[..2]);
        var reversed = new[] { stops[1], stops[0] };
        var differentOrder = await CreateItineraryAsync(editor, reversed);
        await CreateItineraryAsync(editor, [stops[0], stops[2]]);

        var path = $"{Itineraries}/{differentOrder}";
        await ExpectAsync(editor, HttpMethod.Put, $"{path}/stops", HttpStatusCode.Conflict,
            new UpdateDraftStops(stops[..2]));

        var detail = await GetAsync<ItineraryDetail>(editor, path);
        CollectionAssert.AreEqual(reversed, detail.Stops.Select(stop => stop.Id).ToArray());
        Assert.HasCount(3, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
    }

    /// <summary>Races two editors with the same title and checks that each committed route has all its links.</summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ConcurrentCreatesUseTheWholeVisitSequence(bool identical)
    {
        var editor = await LoginAsync();
        var other = await LoginAsync("editor2");
        var stops = await CreateStopsAsync(editor);
        var firstWrite = RequestAsync(editor, HttpMethod.Post, Itineraries, Draft(stops));
        var secondStops = identical ? stops : stops.Reverse().ToArray();
        var secondWrite = RequestAsync(other, HttpMethod.Post, Itineraries, Draft(secondStops));
        using var first = await firstWrite;
        using var second = await secondWrite;

        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.Created, identical ? HttpStatusCode.Conflict : HttpStatusCode.Created },
            new[] { first.StatusCode, second.StatusCode });
        var expectedRoutes = identical ? 1L : 2L;
        Assert.AreEqual(expectedRoutes, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary"));
        Assert.AreEqual(expectedRoutes * stops.Length, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary_stops"));
    }
}
