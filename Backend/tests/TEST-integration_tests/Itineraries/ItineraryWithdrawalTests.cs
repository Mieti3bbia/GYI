using System.Net;
using System.Text.Json;
using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;

namespace FYI.IntegrationTests;

/// <summary>US22 across editor, operator, anonymous catalog and shared-link sessions.</summary>
[TestClass]
public sealed class ItineraryWithdrawalTests : ApiTest
{
    [TestMethod]
    public async Task WithdrawalHidesTheRouteAndRestoresTheSameApprovedSelectionOnRepublication()
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var tourist = NewClient();
        var approved = await SubmitAsync(actor, Experience(id, stops[0], stops[1]));
        await ReviewAsync(editor, id, approved);
        var pending = await SubmitAsync(actor, Experience(id, stops[1], stops[2], "Passeggiata"));
        var original = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
        var proposals = original.Proposals!.ToArray();
        var share = new CreateSharedRoute([approved]);
        var link = await SendAsync<RouteReference>(tourist, HttpMethod.Post, $"{Public}/{id}/shares",
            share, HttpStatusCode.Created);

        await WithdrawItineraryAsync(editor, id);

        var summary = (await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine")).Single();
        Assert.AreEqual(new ItinerarySummary(id, Editorial.Title, ItineraryStatus.Withdrawn), summary);
        var retained = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
        Assert.AreEqual(ItineraryStatus.Withdrawn, retained.Status);
        Assert.IsFalse(retained.AcceptsEconomicStops);
        CollectionAssert.AreEqual(original.Segments.ToArray(), retained.Segments.ToArray());
        CollectionAssert.AreEqual(proposals, retained.Proposals!.ToArray());
        CollectionAssert.AreEquivalent(proposals,
            await GetAsync<EconomicStopProposal[]>(actor, Proposals + "/mine"));

        Assert.HasCount(0, await GetAsync<ItineraryListing[]>(tourist, Public));
        await ExpectAsync(tourist, HttpMethod.Get, $"{Public}/{id}", HttpStatusCode.NotFound);
        await ExpectAsync(tourist, HttpMethod.Post, $"{Public}/{id}/shares", HttpStatusCode.Conflict, share);
        await ExpectAsync(tourist, HttpMethod.Get, $"{Itineraries}/shared/{link.Reference}", HttpStatusCode.Gone);
        var experiences = new EconomicStopsService(IntegrationSuite.Environment.Database);
        Assert.HasCount(0, await experiences.GetPublicVariantsAsync(id, default));
        await ExpectAsync(editor, HttpMethod.Put, ReviewPath(id, pending), HttpStatusCode.Conflict,
            new ReviewEconomicStop(true, null, 1));

        await RepublishAsync(editor, id);
        var visible = await GetAsync<ItineraryDetail>(tourist, $"{Public}/{id}");
        Assert.AreEqual(ItineraryStatus.Confirmed, visible.Status);
        Assert.IsFalse(visible.AcceptsEconomicStops);
        CollectionAssert.AreEqual(stops, visible.Stops.Select(stop => stop.Id).ToArray());
        Assert.AreEqual(approved, visible.Variants.Single().Id);
        Assert.IsNull(visible.PublicationHistory);
        var saved = await GetAsync<SharedRouteSummary>(tourist, $"{Itineraries}/shared/{link.Reference}");
        Assert.AreEqual(approved, saved.SelectedExperienceIds.Single());
        Assert.IsNull(saved.Itinerary.PublicationHistory);
        CollectionAssert.AreEqual(proposals,
            (await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}")).Proposals!.ToArray());
    }

    [TestMethod]
    public async Task NeitherWithdrawalNorRepublicationAcceptsNewWorkOrSendsAnOpeningNotice()
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        await ExpectAsync(actor, HttpMethod.Put, ActivityCaps + "/60121", HttpStatusCode.NoContent);
        var input = Experience(id, stops[0], stops[1]);
        var rejected = await SubmitAsync(actor, input);
        await ReviewAsync(editor, id, rejected, false, "Aggiorna la descrizione");
        const string nearby = Proposals + "/opportunities?latitude=43.51&longitude=13.41&radiusKm=10";
        Assert.HasCount(1, await GetAsync<Opportunity[]>(actor, nearby));

        await WithdrawItineraryAsync(editor, id);
        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/participation",
            HttpStatusCode.NotFound, new ParticipationInput(true));
        await AssertClosed();
        await RepublishAsync(editor, id);
        await AssertClosed();
        await SetParticipationAsync(editor, id, true);
        Assert.AreEqual(id, (await GetAsync<OpenItinerary[]>(actor, Proposals + "/open")).Single().Id);
        Assert.HasCount(1, await GetAsync<Opportunity[]>(actor, nearby));
        Assert.IsTrue((await GetAsync<OperatorInbox>(actor, Inbox)).Notifications.Single(n => n.ProposalId is null).Open);
        await SubmitAsync(actor, input);

        async Task AssertClosed()
        {
            Assert.HasCount(0, await GetAsync<OpenItinerary[]>(actor, Proposals + "/open"));
            Assert.HasCount(0, await GetAsync<Opportunity[]>(actor, nearby));
            var notifications = (await GetAsync<OperatorInbox>(actor, Inbox)).Notifications;
            Assert.IsFalse(notifications.Any(n => n.Open || n.ProposalId is null));
            await ExpectAsync(actor, HttpMethod.Post, Proposals, HttpStatusCode.Conflict, input);
            await ExpectAsync(actor, HttpMethod.Post, $"{Proposals}/mine/{rejected}/resubmit",
                HttpStatusCode.Conflict, input with { Name = "Nuova proposta" });
        }
    }

    [TestMethod]
    public async Task OnlyTheOwnerCanChangePublicationAndStaleActionsNeverUndoWithdrawal()
    {
        var (editor, actor, id, _) = await CreateOpenRouteAsync();
        var foreign = await LoginAsync("editor2");
        var path = $"{Itineraries}/{id}";
        foreach (var action in new[] { "/withdraw", "/republish" })
        {
            await ExpectAsync(NewClient(), HttpMethod.Put, path + action, HttpStatusCode.Unauthorized);
            await ExpectAsync(actor, HttpMethod.Put, path + action, HttpStatusCode.Forbidden);
            await ExpectAsync(foreign, HttpMethod.Put, path + action, HttpStatusCode.NotFound);
            await ExpectAsync(editor, HttpMethod.Put, path + action, HttpStatusCode.NoContent);
            if (action == "/withdraw")
            {
                await ExpectAsync(foreign, HttpMethod.Get, path, HttpStatusCode.NotFound);
                Assert.HasCount(0, await GetAsync<ItinerarySummary[]>(foreign, Itineraries + "/mine"));
                await ExpectAsync(editor, HttpMethod.Put, path + "/confirm", HttpStatusCode.NotFound);
            }
        }
        Assert.HasCount(3, (await GetAsync<ItineraryDetail>(editor, path)).PublicationHistory!);
    }

    [TestMethod]
    public async Task APrivateDraftCannotBeWithdrawnOrRepublished()
    {
        var editor = await LoginAsync();
        var id = await CreateItineraryAsync(editor, await CreateStopsAsync(editor), open: true);
        foreach (var action in new[] { "withdraw", "republish" })
            await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/{action}", HttpStatusCode.Conflict);
        var draft = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
        Assert.AreEqual(ItineraryStatus.Pending, draft.Status);
        Assert.IsTrue(draft.AcceptsEconomicStops);
        Assert.HasCount(0, draft.PublicationHistory!);
    }

    [TestMethod]
    public async Task PrivateCorrectionsRequireTheCurrentStateAndCannotReopenParticipation()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, publish: true);
        var path = $"{Itineraries}/{id}";
        var correction = new UpdateDraft("Un nuovo titolo", Editorial.Theme, Editorial.Description,
            Editorial.GeographicArea, Selection(stops), new(false), ItineraryStatus.Withdrawn);
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.NotFound, correction);
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.BadRequest,
            correction with { ExpectedStatus = ItineraryStatus.Confirmed });

        await WithdrawItineraryAsync(editor, id);
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.NotFound,
            correction with { ExpectedStatus = ItineraryStatus.Pending });
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.BadRequest,
            correction with { Participation = new(true) });
        await ExpectAsync(await LoginAsync("editor2"), HttpMethod.Put, path, HttpStatusCode.NotFound, correction);
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.NoContent, correction);
        var edited = await GetAsync<ItineraryDetail>(editor, path);
        Assert.AreEqual(ItineraryStatus.Withdrawn, edited.Status);
        Assert.IsFalse(edited.AcceptsEconomicStops);
        Assert.AreEqual(correction.Title, edited.Title);
        Assert.HasCount(2, edited.PublicationHistory!);
        await ExpectAsync(NewClient(), HttpMethod.Get, $"{Public}/{id}", HttpStatusCode.NotFound);

        await RepublishAsync(editor, id);
        var published = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.AreEqual(correction.Title, published.Title);
        Assert.IsFalse(published.AcceptsEconomicStops);
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.NotFound, correction);
    }

    [TestMethod]
    public async Task EquivalentPublicationBlocksRepublicationWithoutChangingEitherRoute()
    {
        var (editor, _, id, stops) = await CreateOpenRouteAsync();
        await WithdrawItineraryAsync(editor, id);
        var other = await CreateItineraryAsync(editor, stops, publish: true, title: Editorial.Title + " (copia)");
        var error = await SendAsync<JsonElement>(editor, HttpMethod.Put, $"{Itineraries}/{id}/republish",
            expected: HttpStatusCode.Conflict);
        Assert.Contains("stesse tappe", error.GetProperty("detail").GetString()!);
        Assert.AreEqual(other, (await GetAsync<ItineraryListing[]>(NewClient(), Public)).Single().Id);
        var retained = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
        Assert.AreEqual(ItineraryStatus.Withdrawn, retained.Status);
        Assert.HasCount(2, retained.PublicationHistory!);
    }

    [TestMethod]
    public async Task ConcurrentDecisionsRecordEachTransitionOnceWithEditorAndTimestamp()
    {
        var (editor, _, id, _) = await CreateOpenRouteAsync();
        var owner = (await GetAsync<Identity>(editor, Session)).Id;
        await PublishAsync(editor, id);
        var start = await ScalarAsync<DateTime>("SELECT clock_timestamp()");
        foreach (var action in new[] { "withdraw", "republish", "withdraw" })
        {
            var path = $"{Itineraries}/{id}/{action}";
            var responses = await Task.WhenAll(RequestAsync(editor, HttpMethod.Put, path),
                RequestAsync(editor, HttpMethod.Put, path));
            using var first = responses[0];
            using var second = responses[1];
            CollectionAssert.AreEquivalent(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict },
                new[] { first.StatusCode, second.StatusCode });
        }

        Assert.AreEqual(3L, await ScalarAsync<long>("""
            SELECT count(*) FROM fyi.itinerary_publication_history
            WHERE itinerary_id = @id AND editor_id = @owner AND decided_at BETWEEN @start AND clock_timestamp()
            """, ("id", id), ("owner", owner), ("start", start)));
        var history = (await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}")).PublicationHistory!;
        Assert.HasCount(4, history);
        CollectionAssert.AreEqual(new[] { ItineraryStatus.Withdrawn, ItineraryStatus.Confirmed,
            ItineraryStatus.Withdrawn, ItineraryStatus.Confirmed }, history.Select(h => h.Status).ToArray());
        Assert.AreEqual(ItineraryStatus.Withdrawn, history[1].PreviousStatus);
        Assert.IsTrue(history.All(h => h.DecidedAt.Kind == DateTimeKind.Utc && h.EditorName.Length > 0));
        Assert.IsTrue(history[0].DecidedAt >= history[1].DecidedAt);
    }

    [TestMethod]
    public async Task AuditFailureRollsBackWithdrawalAndParticipationTogether()
    {
        var (editor, _, id, _) = await CreateOpenRouteAsync();
        var owner = (await GetAsync<Identity>(editor, Session)).Id;
        var store = new PostgresDBService(IntegrationSuite.Environment.Database);
        await ExecuteAsync("""
            ALTER TABLE fyi.itinerary_publication_history
            ADD CONSTRAINT test_block_decision CHECK (status <> 'withdrawn')
            """);
        try
        {
            var error = await Assert.ThrowsExactlyAsync<PostgresException>(() =>
                store.WithdrawItineraryAsync(owner, id, default));
            Assert.AreEqual("test_block_decision", error.ConstraintName);
        }
        finally
        {
            await ExecuteAsync("ALTER TABLE fyi.itinerary_publication_history DROP CONSTRAINT test_block_decision");
        }
        Assert.IsTrue((await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).AcceptsEconomicStops);
        Assert.HasCount(1, (await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}")).PublicationHistory!);
    }
}
