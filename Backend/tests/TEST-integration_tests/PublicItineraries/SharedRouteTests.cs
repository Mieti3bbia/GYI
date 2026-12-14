using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>US24 uses separate anonymous clients to create and reopen a route.</summary>
[TestClass]
public sealed class SharedRouteTests : ApiTest
{
    private static string CreatePath(Guid itinerary) => $"{Public}/{itinerary}/shares";
    private static string Link(Guid reference) => $"{Itineraries}/shared/{reference}";

    private async Task<Guid> ShareAsync(Guid itinerary, params Guid[] ids)
    {
        using var response = await RequestAsync(NewClient(), HttpMethod.Post, CreatePath(itinerary),
            new CreateSharedRoute(ids));
        await AssertStatusAsync(response, HttpStatusCode.Created);
        var reference = (await response.Content.ReadFromJsonAsync<RouteReference>())!;
        Assert.AreNotEqual(Guid.Empty, reference.Reference);
        Assert.IsTrue(reference.ExpiresAt > DateTime.UtcNow);
        Assert.IsTrue(response.Headers.Location!.ToString().EndsWith(Link(reference.Reference), StringComparison.Ordinal));
        return reference.Reference;
    }

    [TestMethod]
    public async Task AnonymousLinkPreservesVisitOrderAndOnlyTheChosenExperiences()
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var first = await SubmitAsync(actor, Experience(id, stops[0], stops[1]));
        var second = await SubmitAsync(actor, Experience(id, stops[0], stops[1], "Ingresso") with { Price = 0 });
        var other = await SubmitAsync(actor, Experience(id, stops[1], stops[2], "Visita"));
        foreach (var proposal in new[] { first, second, other }) await ReviewAsync(editor, id, proposal);

        var reference = await ShareAsync(id, second, first);
        var noExtras = await ShareAsync(id);
        Assert.AreNotEqual(reference, noExtras);
        await SetParticipationAsync(editor, id, false);
        using var response = await RequestAsync(NewClient(), HttpMethod.Get, Link(reference));
        await AssertStatusAsync(response, HttpStatusCode.OK);
        Assert.IsTrue(response.Headers.CacheControl?.NoStore);
        Assert.IsFalse(response.Headers.Contains("Set-Cookie"));
        var summary = (await response.Content.ReadFromJsonAsync<SharedRouteSummary>())!;
        Assert.AreEqual(id, summary.Itinerary.Id);
        Assert.IsNull(summary.Itinerary.Proposals);
        CollectionAssert.AreEqual(stops, summary.Itinerary.Stops.Select(stop => stop.Id).ToArray());
        CollectionAssert.AreEqual(new[] { second, first }, summary.SelectedExperienceIds.ToArray());
        Assert.HasCount(0, summary.UnavailableExperiences);
        Assert.HasCount(0, (await GetAsync<SharedRouteSummary>(NewClient(), Link(noExtras))).SelectedExperienceIds);
    }

    [TestMethod]
    public async Task CreationRejectsForeignUnapprovedOrDuplicateSelectionsAndUnpublishedRoutes()
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var other = await CreateItineraryAsync(editor, stops, open: true, title: "Secondo");
        var tourist = NewClient();
        await ExpectAsync(tourist, HttpMethod.Post, CreatePath(other), HttpStatusCode.Conflict, new CreateSharedRoute([]));
        await PublishAsync(editor, other);
        var pending = await SubmitAsync(actor, Experience(id, stops[0], stops[1]));
        var foreign = await SubmitAsync(actor, Experience(other, stops[0], stops[1]));
        await ReviewAsync(editor, other, foreign);
        var valid = await SubmitAsync(actor, Experience(id, stops[1], stops[2]));
        await ReviewAsync(editor, id, valid);
        foreach (var bad in new[] { pending, foreign, Guid.NewGuid() })
            await ExpectAsync(tourist, HttpMethod.Post, CreatePath(id), HttpStatusCode.Conflict,
                new CreateSharedRoute([valid, bad]));
        await ExpectAsync(tourist, HttpMethod.Post, CreatePath(id), HttpStatusCode.BadRequest,
            new CreateSharedRoute([valid, valid]));
        await ExpectAsync(tourist, HttpMethod.Post, CreatePath(id), HttpStatusCode.BadRequest, new { });
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.shared_route"));
    }

    [TestMethod]
    public async Task ChangedExperiencesUseOnlyPublicNamesAndCurrentApprovedPrices()
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var edited = await SubmitAsync(actor, input);
        var removed = await SubmitAsync(actor, input with { Name = "Percorso guidato" });
        await ReviewAsync(editor, id, edited);
        await ReviewAsync(editor, id, removed);
        var link = Link(await ShareAsync(id, edited, removed));
        await ExpectAsync(editor, HttpMethod.Delete, ReviewPath(id, removed), HttpStatusCode.NoContent);
        await ExpectAsync(actor, HttpMethod.Put, $"{Proposals}/mine/{edited}", HttpStatusCode.NoContent,
            input with { Name = "Nome in revisione", Price = 21.30m, Revision = 1 });

        var hidden = await GetAsync<SharedRouteSummary>(NewClient(), link);
        Assert.HasCount(0, hidden.SelectedExperienceIds);
        Assert.HasCount(0, hidden.Itinerary.Variants);
        CollectionAssert.AreEqual(new[] { input.Name, "Percorso guidato" }, hidden.UnavailableExperiences.ToArray());
        Assert.DoesNotContain("Nome in revisione", JsonSerializer.Serialize(hidden));

        await ReviewAsync(editor, id, edited, revision: 2);
        var current = await GetAsync<SharedRouteSummary>(NewClient(), link);
        Assert.AreEqual(edited, current.SelectedExperienceIds.Single());
        Assert.AreEqual(21.30m, current.Itinerary.Variants.Single().Price);
        Assert.AreEqual("Percorso guidato", current.UnavailableExperiences.Single());
    }

    /// <summary>Follows a reference across a change of order, publication checks and reopening.</summary>
    [TestMethod]
    public async Task RepublishedRouteAndReferenceAgreeOnSegmentsAndEligibleExperiences()
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var removed = await SubmitAsync(actor, Experience(id, stops[0], stops[1], "Prima visita"));
        var kept = await SubmitAsync(actor, Experience(id, stops[1], stops[2], "Seconda visita"));
        await ReviewAsync(editor, id, removed);
        await ReviewAsync(editor, id, kept);
        var path = Link(await ShareAsync(id, removed, kept));
        var order = new[] { stops[1], stops[2], stops[0] };

        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.NoContent,
            new RevisePublishedItinerary(Selection(order)));
        var tourist = NewClient();
        await ExpectAsync(tourist, HttpMethod.Get, path, HttpStatusCode.Gone);
        await ExpectAsync(tourist, HttpMethod.Get, $"{Public}/{id}", HttpStatusCode.NotFound);
        await PublishAsync(editor, id);

        var detail = await GetAsync<ItineraryDetail>(tourist, $"{Public}/{id}");
        var shared = await GetAsync<SharedRouteSummary>(tourist, path);
        CollectionAssert.AreEqual(order, shared.Itinerary.Stops.Select(s => s.Id).ToArray());
        CollectionAssert.AreEqual(detail.Segments.ToArray(), shared.Itinerary.Segments.ToArray());
        Assert.IsFalse(shared.Itinerary.AcceptsEconomicStops);
        Assert.AreEqual(kept, detail.Variants.Single().Id);
        Assert.AreEqual(kept, shared.SelectedExperienceIds.Single());
        Assert.AreEqual("Prima visita", shared.UnavailableExperiences.Single());
        Assert.AreEqual(detail.Variants.Single(), shared.Itinerary.Variants.Single());
        await ExpectAsync(actor, HttpMethod.Post, Proposals, HttpStatusCode.Conflict,
            Experience(id, stops[1], stops[2], "Nuova visita"));
    }

    [TestMethod]
    public async Task ARouteUnderRevisionStaysPrivateAndNewSharesOnlyCleanUpExpiredLinks()
    {
        var (_, _, id, _) = await CreateOpenRouteAsync();
        var expired = await ShareAsync(id);
        var active = await ShareAsync(id);
        await ExecuteAsync("UPDATE fyi.shared_route SET expires_at = now() WHERE reference = @id", ("id", expired));
        await ShareAsync(id);
        Assert.AreEqual(2L, await ScalarAsync<long>("SELECT count(*) FROM fyi.shared_route"));
        await ExpectAsync(NewClient(), HttpMethod.Get, Link(expired), HttpStatusCode.NotFound);
        await ExecuteAsync("UPDATE fyi.itinerary SET status = 'pending', title = 'Private draft' WHERE id = @id",
            ("id", id));
        var message = await SendAsync<JsonElement>(NewClient(), HttpMethod.Get, Link(active),
            expected: HttpStatusCode.Gone);
        Assert.Contains("non è pubblicato", message.GetProperty("detail").GetString()!);
        Assert.DoesNotContain("Private draft", message.GetRawText());
    }

    [TestMethod]
    public async Task WithdrawnExpiredMalformedAndUnknownLinksNeverReturnRouteData()
    {
        var (editor, _, id, stops) = await CreateOpenRouteAsync();
        var reference = await ShareAsync(id);
        var other = await CreateItineraryAsync(editor, stops, publish: true, title: "Altra rotta");
        await ShareAsync(other);
        await ExecuteAsync("UPDATE fyi.itinerary SET status = 'withdrawn' WHERE id = @id", ("id", id));
        var withdrawn = await SendAsync<JsonElement>(NewClient(), HttpMethod.Get, Link(reference),
            expected: HttpStatusCode.Gone);
        Assert.Contains("ritirato", withdrawn.GetProperty("detail").GetString()!);
        Assert.IsFalse(withdrawn.TryGetProperty("itinerary", out _));
        await ExecuteAsync("UPDATE fyi.shared_route SET expires_at = now() WHERE reference = @id", ("id", reference));
        foreach (var path in new[] { Link(reference), Link(other), Link(Guid.NewGuid()), Itineraries + "/shared/invalid" })
        {
            var message = await SendAsync<JsonElement>(NewClient(), HttpMethod.Get, path, expected: HttpStatusCode.NotFound);
            Assert.Contains("non è valido o è scaduto", message.GetProperty("detail").GetString()!);
            Assert.DoesNotContain("Altra rotta", message.GetRawText());
            Assert.DoesNotContain(Editorial.Title, message.GetRawText());
        }
    }
}
