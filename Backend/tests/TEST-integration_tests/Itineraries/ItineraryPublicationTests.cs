using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.IntegrationTests;

/// <summary>
/// Publication, editor ownership, revisions, participation, and deletion of complete itineraries.
/// </summary>
[TestClass]
public sealed class ItineraryPublicationTests : ApiTest
{
    /// <summary>
    /// Publishes the same draft twice and verifies the public metadata, exact stop order, consecutive
    /// segments, and persisted editor attribution.
    /// </summary>
    [TestMethod]
    public async Task PublishingKeepsTheEditorialFieldsAndExactVisitOrder()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        Guid[] route = [stops[2], stops[0], stops[1]];
        var id = await CreateItineraryAsync(editor, route, open: true);
        var tourist = NewClient();
        Assert.HasCount(0, await GetAsync<ItinerarySummary[]>(tourist, Public));
        await PublishAsync(editor, id);
        await PublishAsync(editor, id);

        var summary = (await GetAsync<ItinerarySummary[]>(tourist, Public)).Single();
        Assert.AreEqual(new ItinerarySummary(id, Editorial.Title, ItineraryStatus.Confirmed), summary);
        var detail = await GetAsync<ItineraryDetail>(tourist, $"{Public}/{id}");
        Assert.AreEqual(Editorial.Title, detail.Title);
        Assert.AreEqual(Editorial.Theme, detail.Theme);
        Assert.AreEqual(Editorial.Description, detail.Description);
        Assert.AreEqual(Editorial.GeographicArea, detail.GeographicArea);
        Assert.IsTrue(detail.AcceptsEconomicStops);
        CollectionAssert.AreEqual(route, detail.Stops.Select(stop => stop.Id).ToArray());
        CollectionAssert.AreEqual(new[] { new Segment(id, route[0], route[1], 1), new Segment(id, route[1], route[2], 2) },
            detail.Segments.ToArray());
        var actor = (await GetAsync<Identity>(editor, Session)).Id;
        Assert.AreEqual(actor, await ScalarAsync<Guid>("SELECT updated_by FROM fyi.itinerary WHERE id = @id", ("id", id)));
    }

    /// <summary>
    /// Sets distinct fixture timestamps to check newest-first ordering across editors while drafts stay in
    /// the owner's view.
    /// </summary>
    [TestMethod]
    public async Task PublicCatalogShowsConfirmedRoutesFromBothEditorsInNewestFirstOrder()
    {
        var editor = await LoginAsync();
        var other = await LoginAsync("editor2");
        var stops = await CreateStopsAsync(editor);
        var older = await CreateItineraryAsync(editor, stops, publish: true, title: "Musei");
        var newest = await CreateItineraryAsync(other, stops, publish: true, title: "Fortificazioni");
        var pending = await CreateItineraryAsync(editor, stops, title: "Sentieri");
        await ExecuteAsync("""
            UPDATE fyi.itinerary SET created_at = CASE WHEN id = @older
                THEN TIMESTAMP '2026-01-01' ELSE TIMESTAMP '2026-01-02' END
            """, ("older", older));

        var tourist = NewClient();
        CollectionAssert.AreEqual(new[] { newest, older },
            (await GetAsync<ItinerarySummary[]>(tourist, Public)).Select(item => item.Id).ToArray());
        await ExpectAsync(tourist, HttpMethod.Get, $"{Public}/{pending}", HttpStatusCode.NotFound);
        await ExpectAsync(tourist, HttpMethod.Get, $"{Public}/{Guid.NewGuid()}", HttpStatusCode.NotFound);
        CollectionAssert.AreEqual(new[] { pending, older },
            (await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine")).Select(item => item.Id).ToArray());
        Assert.AreEqual(newest, (await GetAsync<ItinerarySummary[]>(other, Itineraries + "/mine")).Single().Id);
    }

    /// <summary>
    /// Seeds private itineraries with broken requirements to verify that publication validates persisted route data
    /// as well as incoming requests.
    /// </summary>
    [TestMethod]
    [DataRow("short-route", false)]
    [DataRow("duplicate-links", false)]
    [DataRow("unaccepted-stop", false)]
    [DataRow("missing-theme", false)]
    [DataRow("blank-description", false)]
    [DataRow("short-route", true)]
    [DataRow("duplicate-links", true)]
    [DataRow("unaccepted-stop", true)]
    [DataRow("missing-theme", true)]
    [DataRow("blank-description", true)]
    public async Task InvalidStoredItinerariesCannotBePublished(string defect, bool republish)
    {
        var editor = await LoginAsync();
        var stops = (await CreateStopsAsync(editor))[..2];
        var id = await CreateItineraryAsync(editor, stops, open: true, publish: republish);
        if (republish) await WithdrawItineraryAsync(editor, id);
        switch (defect)
        {
            case "short-route":
                await ExecuteAsync("DELETE FROM fyi.itinerary_stops WHERE itinerary_id = @id AND stop_id = @stop",
                    ("id", id), ("stop", stops[1]));
                break;
            case "duplicate-links":
                await ExecuteAsync("UPDATE fyi.itinerary_stops SET stop_id = @stop WHERE itinerary_id = @id",
                    ("id", id), ("stop", stops[0]));
                break;
            case "unaccepted-stop":
                await ExecuteAsync("UPDATE fyi.stop SET status = 'Proposed' WHERE id = @id", ("id", stops[1]));
                break;
            default:
                await ExecuteAsync("""
                    UPDATE fyi.itinerary SET theme = CASE WHEN @defect = 'missing-theme' THEN NULL ELSE theme END,
                        description = CASE WHEN @defect = 'blank-description' THEN ' ' ELSE description END
                    WHERE id = @id
                    """, ("defect", defect), ("id", id));
                break;
        }

        var action = republish ? "republish" : "confirm";
        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/{action}", HttpStatusCode.Conflict);
        var detail = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
        Assert.AreEqual(republish ? ItineraryStatus.Withdrawn : ItineraryStatus.Pending, detail.Status);
        Assert.HasCount(republish ? 2 : 0, detail.PublicationHistory!);
        Assert.AreEqual(!republish, detail.AcceptsEconomicStops);
        Assert.HasCount(0, await GetAsync<ItinerarySummary[]>(NewClient(), Public));
    }

    /// <summary>
    /// Exercises editor-only actions using a second editor and checks the first editor's original route and
    /// metadata after each denial.
    /// </summary>
    [TestMethod]
    [DataRow("detail", false)]
    [DataRow("detail", true)]
    [DataRow("update", false)]
    [DataRow("stops", false)]
    [DataRow("publish", false)]
    [DataRow("revision", true)]
    [DataRow("participation", true)]
    [DataRow("delete", false)]
    [DataRow("delete", true)]
    public async Task ASecondEditorCannotActOnTheOwnersItinerary(string action, bool published)
    {
        var editor = await LoginAsync();
        var other = await LoginAsync("editor2");
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, publish: published);
        var path = $"{Itineraries}/{id}";
        var (method, suffix, body) = action switch
        {
            "detail" => (HttpMethod.Get, "", (object?)null),
            "update" => (HttpMethod.Put, "", new UpdateDraft("Intruso", ItineraryTheme.Naturalistico, "Prova", "Lazio", Selection(stops))),
            "stops" => (HttpMethod.Put, "/stops", new UpdateDraftStops([stops[2], stops[0]])),
            "publish" => (HttpMethod.Put, "/confirm", null),
            "revision" => (HttpMethod.Put, "/revision", new RevisePublishedItinerary(Selection(stops[1], stops[0]))),
            "participation" => (HttpMethod.Put, "/participation", new ParticipationInput(true)),
            _ => (HttpMethod.Delete, "", null)
        };
        await ExpectAsync(other, method, path + suffix, HttpStatusCode.NotFound, body);

        Assert.HasCount(0, await GetAsync<ItinerarySummary[]>(other, Itineraries + "/mine"));
        var ownerDetail = await GetAsync<ItineraryDetail>(editor, path);
        Assert.AreEqual(Editorial.Title, ownerDetail.Title);
        Assert.AreEqual(published ? ItineraryStatus.Confirmed : ItineraryStatus.Pending, ownerDetail.Status);
        Assert.IsFalse(ownerDetail.AcceptsEconomicStops);
        CollectionAssert.AreEqual(stops, ownerDetail.Stops.Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Without an explicit participation setting, a changed route closes participation while
    /// a metadata-only change preserves the current choice. Both require confirmation.
    /// </summary>
    [TestMethod]
    [DataRow(true, true, false)]
    [DataRow(true, false, true)]
    [DataRow(false, true, false)]
    [DataRow(false, false, false)]
    public async Task RevisionWithOmittedParticipationUsesTheRouteChange(bool open, bool reorder, bool expectedOpen)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, open, publish: true);
        var order = reorder ? stops.Reverse().ToArray() : stops;
        var fields = reorder ? Editorial : Editorial with { Theme = ItineraryTheme.Scientifico };
        var path = $"{Itineraries}/{id}";

        await ExpectAsync(editor, HttpMethod.Put, path + "/revision", HttpStatusCode.NoContent,
            new RevisePublishedItinerary(Selection(order), Fields: fields));

        var pending = await GetAsync<ItineraryDetail>(editor, path);
        Assert.AreEqual(ItineraryStatus.Pending, pending.Status);
        Assert.AreEqual(expectedOpen, pending.AcceptsEconomicStops);
        await PublishAsync(editor, id);
        var published = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.AreEqual(expectedOpen, published.AcceptsEconomicStops);
        Assert.AreEqual(fields.Theme, published.Theme);
        CollectionAssert.AreEqual(order, published.Stops.Select(stop => stop.Id).ToArray());
    }

    [TestMethod]
    public async Task ResendingIdenticalFieldsWithParticipationKeepsThePublicRouteAndItsLinks()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, publish: true);
        const string links = "SELECT array_agg(id ORDER BY \"order\") FROM fyi.itinerary_stops WHERE itinerary_id = @id";
        var original = await ScalarAsync<Guid[]>(links, ("id", id));

        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.NoContent,
            new RevisePublishedItinerary(Selection(stops), new ParticipationInput(true), Editorial));

        var current = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.IsTrue(current.AcceptsEconomicStops);
        CollectionAssert.AreEqual(original, await ScalarAsync<Guid[]>(links, ("id", id)));
    }

    /// <summary>
    /// Applies each supported revision shape, checks the pending state under the same ID, and publishes the
    /// new sequence.
    /// </summary>
    [TestMethod]
    [DataRow("reorder")]
    [DataRow("extend")]
    [DataRow("remove")]
    [DataRow("edit-details")]
    [DataRow("add-manual-stop")]
    public async Task RevisingThePublishedRouteOverwritesItAndRequiresRepublication(string change)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var original = change == "extend" ? stops[..2] : stops;
        var id = await CreateItineraryAsync(editor, original, open: true, publish: true);
        var desired = change switch
        {
            "reorder" => new[] { stops[1], stops[2], stops[0] },
            "extend" => stops,
            "remove" => new[] { stops[0], stops[2] },
            _ => original
        };
        var newFields = change == "edit-details"
            ? new ItineraryFields("Palazzi", ItineraryTheme.Architettonico, "Una visita guidata", "Umbria")
            : null;
        var selection = Selection(desired);
        if (change == "add-manual-stop") selection = [.. selection, new DraftStopChange(null, StopInput(4))];

        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.NoContent,
            new RevisePublishedItinerary(selection, new ParticipationInput(true), newFields));
        await ExpectAsync(NewClient(), HttpMethod.Get, $"{Public}/{id}", HttpStatusCode.NotFound);
        var pending = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
        Assert.AreEqual(ItineraryStatus.Pending, pending.Status);
        Assert.AreEqual(id, pending.Id);
        Assert.AreEqual(newFields ?? Editorial, new ItineraryFields(pending.Title, pending.Theme!.Value,
            pending.Description, pending.GeographicArea!));
        Assert.IsTrue(pending.AcceptsEconomicStops);
        if (change == "add-manual-stop")
        {
            Assert.AreEqual("Tappa 4", pending.Stops[^1].Name);
            desired = [.. desired, pending.Stops[^1].Id];
        }
        CollectionAssert.AreEqual(desired, pending.Stops.Select(stop => stop.Id).ToArray());

        await PublishAsync(editor, id);
        var published = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        CollectionAssert.AreEqual(desired, published.Stops.Select(stop => stop.Id).ToArray());
        Assert.HasCount(desired.Length - 1, published.Segments);
        Assert.AreEqual(new Segment(id, desired[0], desired[1], 1), published.Segments[0]);
        Assert.AreEqual(ItineraryStatus.Confirmed, published.Status);
        Assert.AreEqual(1L, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary"));
    }

    /// <summary>
    /// Uses invalid, too-short, or unchanged selections and verifies that a failed revision leaves the
    /// confirmed route visible and intact.
    /// </summary>
    [TestMethod]
    [DataRow("zero")]
    [DataRow("one")]
    [DataRow("duplicate")]
    [DataRow("unknown")]
    [DataRow("mixed-stop")]
    [DataRow("unchanged")]
    public async Task AnInvalidRevisionLeavesThePublishedRouteIntact(string defect)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, open: true, publish: true);
        DraftStopChange[] requested = defect switch
        {
            "zero" => [],
            "one" => Selection(stops[0]),
            "duplicate" => Selection(stops[0], stops[0]),
            "unknown" => Selection(stops[0], Guid.NewGuid()),
            "mixed-stop" => [new(stops[0], StopInput(4)), new(stops[1], null)],
            _ => Selection(stops)
        };
        var response = await SendAsync<JsonElement>(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision",
            new RevisePublishedItinerary(requested), HttpStatusCode.BadRequest);

        HasError(response, "stopIds");
        var detail = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.IsTrue(detail.AcceptsEconomicStops);
        Assert.AreEqual(ItineraryStatus.Confirmed, detail.Status);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Attempts draft-only edits against a confirmed itinerary to verify that those endpoints cannot
    /// circumvent the revision workflow.
    /// </summary>
    [TestMethod]
    public async Task DraftUpdatesCannotBypassThePublishedRevisionWorkflow()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, publish: true);
        var path = $"{Itineraries}/{id}";
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.NotFound,
            new UpdateDraft("Nuovo", ItineraryTheme.Artistico, "Descrizione", "Marche", Selection(stops)));
        await ExpectAsync(editor, HttpMethod.Put, path + "/stops", HttpStatusCode.NotFound,
            new UpdateDraftStops([stops[2], stops[1]]));
        Assert.AreEqual(Editorial.Title, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Title);
    }

    /// <summary>
    /// Verifies that published-revision and participation endpoints reject draft itineraries without
    /// rewriting their sequence.
    /// </summary>
    [TestMethod]
    public async Task ARevisionRequiresPublicationAndParticipationCannotBeOpenedOnADraft()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops);
        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.Conflict,
            new RevisePublishedItinerary(Selection(stops[1], stops[0])));
        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/participation", HttpStatusCode.NotFound,
            new ParticipationInput(true));

        var detail = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
        Assert.IsFalse(detail.AcceptsEconomicStops);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Exercises both participation entry points and checks that switching the flag alone keeps the route
    /// confirmed and ordered.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ChangingOnlyParticipationKeepsTheItineraryPublished(bool useRevision)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, publish: true);
        if (useRevision)
        {
            await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.NoContent,
                new RevisePublishedItinerary(Selection(stops), new ParticipationInput(true)));
        }
        else
        {
            await SetParticipationAsync(editor, id, true);
        }

        var detail = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.IsTrue(detail.AcceptsEconomicStops);
        Assert.AreEqual(ItineraryStatus.Confirmed, detail.Status);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Deletes a draft or published route containing an inline stop and checks the removal of its links and
    /// private stop alongside shared catalog retention.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task DeletingAnItineraryRemovesItsRouteAndPrivateStops(bool published)
    {
        var editor = await LoginAsync();
        var catalog = await CreateStopsAsync(editor);
        var summary = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            Draft([]) with { StopIds = null, Stops = [new(catalog[0], null), new(null, StopInput(4))] },
            HttpStatusCode.Created);
        var path = $"{Itineraries}/{summary.Id}";
        if (published) await PublishAsync(editor, summary.Id);

        await ExpectAsync(editor, HttpMethod.Delete, path, HttpStatusCode.NoContent);

        await ExpectAsync(editor, HttpMethod.Delete, path, HttpStatusCode.NotFound);
        await ExpectAsync(editor, HttpMethod.Get, path, HttpStatusCode.NotFound);
        await ExpectAsync(NewClient(), HttpMethod.Get, $"{Public}/{summary.Id}", HttpStatusCode.NotFound);
        Assert.HasCount(catalog.Length, await GetAsync<Stop[]>(editor, Catalog));
        Assert.AreEqual((long)catalog.Length, await ScalarAsync<long>("SELECT count(*) FROM fyi.stop"));
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary_stops"));
    }

    /// <summary>
    /// Seeds a legacy cross-itinerary reference so the database rejects deletion, then checks that both visit
    /// sequences survive the rollback.
    /// </summary>
    [TestMethod]
    public async Task ADeletionConflictRollsBackChangesToBothItineraries()
    {
        var editor = await LoginAsync();
        var catalog = await CreateStopsAsync(editor);
        var owner = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            Draft([]) with { StopIds = null, Stops = [new(catalog[0], null), new(null, StopInput(4))] },
            HttpStatusCode.Created);
        var path = $"{Itineraries}/{owner.Id}";
        var detail = await GetAsync<ItineraryDetail>(editor, path);
        var dependent = await CreateItineraryAsync(editor, catalog[..2], title: "Percorso storico");
        await ExecuteAsync("""
            UPDATE fyi.itinerary_stops SET stop_id = @private
            WHERE itinerary_id = @dependent AND stop_id = @catalog
            """, ("private", detail.Stops[1].Id), ("dependent", dependent), ("catalog", catalog[1]));

        await ExpectAsync(editor, HttpMethod.Delete, path, HttpStatusCode.Conflict);
        foreach (var id in new[] { owner.Id, dependent })
        {
            var readBack = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
            CollectionAssert.AreEqual(detail.Stops.Select(stop => stop.Id).ToArray(),
                readBack.Stops.Select(stop => stop.Id).ToArray());
        }
    }
}
