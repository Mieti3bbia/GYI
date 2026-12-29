using System.Net;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>US14. Exercise the editor and anonymous contracts against the same published segments.</summary>
[TestClass]
public sealed class RankingTests : ApiTest
{
    private static string Ranking(Guid route, Guid from, Guid to) =>
        $"{Itineraries}/{route}/segments/{from}/{to}/ranking";

    private static Task SetAsync(HttpClient editor, Guid route, Guid from, Guid to, bool enabled = true) =>
        ExpectAsync(editor, HttpMethod.Put, Ranking(route, from, to), HttpStatusCode.NoContent, new { enabled });

    private static Task VoteAsync(HttpClient visitor, Guid id, int score) =>
        ExpectAsync(visitor, HttpMethod.Put, $"{Proposals}/{id}/ratings/mine", HttpStatusCode.NoContent, new { score });

    private static async Task<Guid> ApproveAsync(HttpClient editor, HttpClient owner, Guid route,
        Guid from, Guid to, string name)
    {
        var id = await SubmitAsync(owner, Experience(route, from, to, name));
        await ReviewAsync(editor, route, id);
        return id;
    }

    private static void AssertRanking(IEnumerable<EconomicStopVariant> items, params Guid[] expected)
    {
        var variants = items.ToArray();
        CollectionAssert.AreEqual(expected, variants.Select(item => item.Id).ToArray());
        for (var index = 0; index < variants.Length; index++)
            Assert.AreEqual(index + 1, variants[index].Position);
    }

    [TestMethod]
    public async Task DisabledByDefaultAndTogglingOneLegPreservesTheOtherAndRestoresCatalogOrder()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var visitor = NewClient();
        var first = await ApproveAsync(editor, owner, route, stops[0], stops[1], "Prima");
        var other = await ApproveAsync(editor, owner, route, stops[1], stops[2], "Altra");
        var last = await ApproveAsync(editor, owner, route, stops[0], stops[1], "Ultima");
        await VoteAsync(visitor, last, 4);
        await VoteAsync(visitor, other, 5);
        var path = $"{Public}/{route}";
        var original = await GetAsync<ItineraryDetail>(visitor, path);
        Assert.IsTrue(original.Segments.All(leg => !leg.RankingEnabled));
        Assert.IsTrue(original.Variants.All(item => item.Position is null));
        CollectionAssert.AreEqual(new[] { first, other, last }, original.Variants.Select(item => item.Id).ToArray());

        await SetAsync(editor, route, stops[0], stops[1]);
        await SetAsync(editor, route, stops[0], stops[1]);
        var privateDetail = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{route}");
        Assert.IsTrue(privateDetail.Segments[0].RankingEnabled);
        Assert.IsFalse(privateDetail.Segments[1].RankingEnabled);
        var ranked = await GetAsync<ItineraryDetail>(visitor, path);
        CollectionAssert.AreEqual(privateDetail.Segments.ToArray(), ranked.Segments.ToArray());
        Assert.AreEqual(original.Status, ranked.Status);
        Assert.AreEqual(original.AcceptsEconomicStops, ranked.AcceptsEconomicStops);
        AssertRanking(ranked.Variants.Where(item => item.DepartureStopId == stops[0]), last, first);
        Assert.AreEqual(original.Variants[1], ranked.Variants[1]);

        await SetAsync(editor, route, stops[1], stops[2]);
        var both = await GetAsync<ItineraryDetail>(visitor, path);
        AssertRanking(both.Variants.Where(item => item.DepartureStopId == stops[1]), other);
        await SetAsync(editor, route, stops[0], stops[1], false);
        await SetAsync(editor, route, stops[1], stops[2], false);
        var restored = await GetAsync<ItineraryDetail>(visitor, path);
        CollectionAssert.AreEqual(original.Variants.ToArray(), restored.Variants.ToArray());
    }

    [TestMethod]
    public async Task LiveAveragesCountsApprovalTimeAndTitleResolveTiesWithUnratedLast()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        await SetAsync(editor, route, stops[0], stops[1]);
        var visitor = NewClient();
        var second = NewClient();
        async Task<Guid> Add(string name, int day, params int[] votes)
        {
            var id = await ApproveAsync(editor, owner, route, stops[0], stops[1], name);
            // Set exact approval ties without relying on the resolution of the machine's clock.
            await ExecuteAsync("UPDATE fyi.economic_stop_proposal SET reviewed_at = @date WHERE id = @id",
                ("date", new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc)), ("id", id));
            if (votes.Length > 0) await VoteAsync(visitor, id, votes[0]);
            if (votes.Length > 1) await VoteAsync(second, id, votes[1]);
            return id;
        }

        var later = await Add("Aperitivo", 2);
        var earlier = await Add("Zafferano", 1);
        var zeta = await Add("Zaino", 3, 4);
        var alpha = await Add("artigianato", 3, 4);
        var oldest = await Add("Zoo", 1, 4);
        var more = await Add("Vino", 5, 3, 5);
        var best = await Add("Piazza", 6, 5);
        var low = await Add("Mostra", 1, 1);
        await SubmitAsync(owner, Experience(route, stops[0], stops[1], "Ancora in esame"));

        var items = (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{route}")).Variants;
        AssertRanking(items, best, more, oldest, alpha, zeta, low, earlier, later);
        Assert.AreEqual(4m, items[1].AverageScore);
        Assert.AreEqual(2, items[1].RatingCount);
        Assert.IsTrue(items.TakeLast(2).All(item => item.AverageScore is null && item.RatingCount == 0));
    }

    [TestMethod]
    public async Task EachConsultationReflectsChangedRatingsPendingAndWithdrawnExperiences()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var tourist = NewClient();
        var path = $"{Public}/{route}";
        var first = await ApproveAsync(editor, owner, route, stops[0], stops[1], "Prima");
        var second = await ApproveAsync(editor, owner, route, stops[0], stops[1], "Seconda");
        await VoteAsync(tourist, first, 3);
        await VoteAsync(tourist, second, 5);
        await SetAsync(editor, route, stops[0], stops[1]);
        AssertRanking((await GetAsync<ItineraryDetail>(tourist, path)).Variants, second, first);
        await VoteAsync(tourist, second, 2);
        AssertRanking((await GetAsync<ItineraryDetail>(tourist, path)).Variants, first, second);

        await ExpectAsync(owner, HttpMethod.Put, $"{Proposals}/mine/{first}", HttpStatusCode.NoContent,
            Experience(route, stops[0], stops[1], "Prima aggiornata") with { Revision = 1 });
        AssertRanking((await GetAsync<ItineraryDetail>(tourist, path)).Variants, second);
        await ExpectAsync(owner, HttpMethod.Delete, $"{Proposals}/mine/{second}", HttpStatusCode.NoContent);
        AssertRanking((await GetAsync<ItineraryDetail>(tourist, path)).Variants);
        await ReviewAsync(editor, route, first, revision: 2);
        AssertRanking((await GetAsync<ItineraryDetail>(tourist, path)).Variants, first);
    }

    [TestMethod]
    public async Task SharedSelectionsRetainVisitOrderWhenTheLiveRankingChanges()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var first = await ApproveAsync(editor, owner, route, stops[0], stops[1], "Prima");
        var second = await ApproveAsync(editor, owner, route, stops[0], stops[1], "Seconda");
        var reference = await SendAsync<RouteReference>(NewClient(), HttpMethod.Post, $"{Public}/{route}/shares",
            new CreateSharedRoute([first, second]), HttpStatusCode.Created);
        await VoteAsync(NewClient(), second, 5);
        await SetAsync(editor, route, stops[0], stops[1]);
        var preview = await SendAsync<VisitSelection>(NewClient(), HttpMethod.Post, $"{Public}/{route}/summary",
            new CreateSharedRoute([first]));
        Assert.AreEqual(2, preview.Experiences.Single().Position);
        var shared = await GetAsync<SharedRouteSummary>(NewClient(), $"{Itineraries}/shared/{reference.Reference}");
        CollectionAssert.AreEqual(new[] { first, second }, shared.SelectedExperienceIds.ToArray());
        AssertRanking(shared.Itinerary.Variants, second, first);
        Assert.AreEqual(5m, shared.Itinerary.Variants[0].AverageScore);
    }

    [TestMethod]
    public async Task OnlyTheOwnerCanChangeAnExistingDirectedSegmentWithAnExplicitValue()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var path = Ranking(route, stops[0], stops[1]);
        var otherEditor = await LoginAsync("editor2");
        foreach (var enabled in new[] { true, false })
        {
            var input = new { enabled };
            await ExpectAsync(NewClient(), HttpMethod.Put, path, HttpStatusCode.Unauthorized, input);
            await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.Forbidden, input);
            await ExpectAsync(otherEditor, HttpMethod.Put, path, HttpStatusCode.NotFound, input);
            await ExpectAsync(editor, HttpMethod.Put, Ranking(route, stops[1], stops[0]), HttpStatusCode.NotFound, input);
            await ExpectAsync(editor, HttpMethod.Put, Ranking(route, stops[0], stops[2]), HttpStatusCode.NotFound, input);
            await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.BadRequest, new { });
            Assert.AreEqual(!enabled, (await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{route}")).Segments[0].RankingEnabled);
            await SetAsync(editor, route, stops[0], stops[1], enabled);
        }
    }

    [TestMethod]
    public async Task OnlyUnchangedLegsRetainTheirPreferenceAcrossRouteEdits()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var route = await CreateItineraryAsync(editor, stops);
        var path = $"{Itineraries}/{route}";
        await SetAsync(editor, route, stops[0], stops[1]);
        await SetAsync(editor, route, stops[1], stops[2]);
        await ExpectAsync(editor, HttpMethod.Put, $"{path}/stops", HttpStatusCode.NoContent,
            new UpdateDraftStops([stops[2], stops[0], stops[1]]));
        var changed = await GetAsync<ItineraryDetail>(editor, path);
        Assert.IsFalse(changed.Segments[0].RankingEnabled);
        Assert.IsTrue(changed.Segments[1].RankingEnabled);
        await ExpectAsync(editor, HttpMethod.Put, $"{path}/stops", HttpStatusCode.NoContent, new UpdateDraftStops(stops));
        await PublishAsync(editor, route);
        var restored = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{route}");
        Assert.IsTrue(restored.Segments[0].RankingEnabled);
        Assert.IsFalse(restored.Segments[1].RankingEnabled);
    }
}
