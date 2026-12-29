using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>US13. Independent HTTP clients represent anonymous browser sessions, with no bookings.</summary>
[TestClass]
public sealed class RatingTests : ApiTest
{
    private static string Ratings(Guid id) => $"{Proposals}/{id}/ratings";
    private static string Mine(Guid id) => Ratings(id) + "/mine";
    private static string Comments(Guid route, Guid id) => ReviewPath(route, id) + "/ratings";

    private async Task<(HttpClient Editor, HttpClient Operator, Guid Route, Guid Id)> ApprovedAsync()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var id = await SubmitAsync(owner, Experience(route, stops[0], stops[1]));
        await ReviewAsync(editor, route, id);
        return (editor, owner, route, id);
    }

    private static Task VoteAsync(HttpClient client, Guid id, int score, string? comment = null) =>
        ExpectAsync(client, HttpMethod.Put, Mine(id), HttpStatusCode.NoContent, new { score, comment });

    [TestMethod]
    public async Task AnonymousSessionStartsOnRatingAccessAndCanVoteWithoutAVisitOrComment()
    {
        var (editor, _, route, id) = await ApprovedAsync();
        await SetParticipationAsync(editor, route, false);
        var tourist = NewClient();
        var variant = (await GetAsync<ItineraryDetail>(tourist, $"{Public}/{route}")).Variants.Single();
        Assert.IsNull(variant.AverageScore);
        Assert.AreEqual(0, variant.RatingCount);

        using var response = await tourist.GetAsync(Ratings(id));
        await AssertStatusAsync(response, HttpStatusCode.OK);
        Assert.IsTrue(response.Headers.CacheControl?.NoStore);
        var cookie = response.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant();
        StringAssert.Contains(cookie, "httponly");
        StringAssert.Contains(cookie, "samesite=strict");
        Assert.IsFalse(cookie.Contains("expires=") || cookie.Contains("max-age="));
        var empty = await response.Content.ReadFromJsonAsync<ExperienceRatings>();
        Assert.IsNotNull(empty);
        Assert.IsNull(empty.AverageScore);
        Assert.IsNull(empty.Mine);
        Assert.AreEqual(0, empty.RatingCount);
        Assert.HasCount(0, empty.Comments);

        await ExpectAsync(tourist, HttpMethod.Put, Mine(id), HttpStatusCode.NoContent, new { score = 1 });
        var result = await GetAsync<ExperienceRatings>(tourist, Ratings(id));
        Assert.AreEqual(new PersonalRating(1, null, false), result.Mine);
        Assert.AreEqual(1m, result.AverageScore);
        Assert.AreEqual(1, result.RatingCount);
        Assert.HasCount(0, result.Comments);
        Assert.IsNull((await GetAsync<ExperienceRatings>(NewClient(), Ratings(id))).Mine);
    }

    [TestMethod]
    public async Task OnlyTheFirstSuccessfulReadOrVoteIssuesASessionCookie()
    {
        var (_, _, _, id) = await ApprovedAsync();
        var guest = NewClient();
        var unknown = Guid.NewGuid();
        using var missing = await guest.GetAsync(Ratings(unknown));
        using var rejected = await guest.PutAsJsonAsync(Mine(unknown), new { score = 4 });
        using var absent = await guest.DeleteAsync(Mine(id));
        foreach (var response in new[] { missing, rejected, absent })
        {
            await AssertStatusAsync(response, HttpStatusCode.NotFound);
            Assert.IsFalse(response.Headers.Contains("Set-Cookie"));
        }

        using var first = await guest.PutAsJsonAsync(Mine(id), new { score = 4 });
        await AssertStatusAsync(first, HttpStatusCode.NoContent);
        Assert.IsTrue(first.Headers.Contains("Set-Cookie"));
        using var read = await guest.GetAsync(Ratings(id));
        using var edit = await guest.PutAsJsonAsync(Mine(id), new { score = 2 });
        await AssertStatusAsync(read, HttpStatusCode.OK);
        await AssertStatusAsync(edit, HttpStatusCode.NoContent);
        Assert.IsFalse(read.Headers.Contains("Set-Cookie"));
        Assert.IsFalse(edit.Headers.Contains("Set-Cookie"));
        Assert.AreEqual(2, (await GetAsync<ExperienceRatings>(guest, Ratings(id))).Mine!.Score);
    }

    [TestMethod]
    public async Task AHiddenCommentStillContributesWhenThereAreNoVisibleComments()
    {
        var (editor, _, route, id) = await ApprovedAsync();
        var guest = NewClient();
        await VoteAsync(guest, id, 3, "Solo per la moderazione");
        var path = Comments(route, id);
        var comment = (await GetAsync<ExperienceRatings>(editor, path)).Comments.Single();
        await ExpectAsync(editor, HttpMethod.Put, $"{path}/{comment.CommentId}/hide",
            HttpStatusCode.NoContent, new { reason = "Fuori tema" });

        var visitor = await GetAsync<ExperienceRatings>(NewClient(), Ratings(id));
        Assert.AreEqual(3m, visitor.AverageScore);
        Assert.AreEqual(1, visitor.RatingCount);
        Assert.IsNull(visitor.Mine);
        Assert.HasCount(0, visitor.Comments);
        var author = await GetAsync<ExperienceRatings>(guest, Ratings(id));
        Assert.AreEqual(new PersonalRating(3, null, true), author.Mine);
        Assert.HasCount(0, author.Comments);
    }

    [TestMethod]
    public async Task InvalidScoresAndCommentsLeaveThePreviousVoteIntact()
    {
        var (_, _, _, id) = await ApprovedAsync();
        var guest = NewClient();
        var max = new string('a', 499) + "🌼";
        await VoteAsync(guest, id, 5, max);
        foreach (var invalid in new object[] { new { }, new { score = (int?)null }, new { score = -1 },
                     new { score = 0 }, new { score = 6 }, new { score = 4.5 }, new { score = "3" },
                     new { score = false }, new { score = 3, comment = max + "x" },
                     new { score = 3, comment = new string(' ', 501) }, new { score = 3, comment = "a\0b" } })
            await ExpectAsync(guest, HttpMethod.Put, Mine(id), HttpStatusCode.BadRequest, invalid);
        var result = await GetAsync<ExperienceRatings>(guest, Ratings(id));
        Assert.AreEqual(new PersonalRating(5, max, false), result.Mine);
        Assert.AreEqual(1, result.RatingCount);
    }

    [TestMethod]
    public async Task OnlyAnApprovedExperienceOnAPublicRouteCanReceiveVotes()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var pending = await SubmitAsync(owner, Experience(route, stops[0], stops[1]));
        var rejected = await SubmitAsync(owner, Experience(route, stops[0], stops[1], "Rifiutata"));
        var removed = await SubmitAsync(owner, Experience(route, stops[0], stops[1], "Rimossa"));
        var withdrawn = await SubmitAsync(owner, Experience(route, stops[0], stops[1], "Ritirata"));
        await ReviewAsync(editor, route, rejected, false, "Non pertinente");
        await ReviewAsync(editor, route, removed);
        await ReviewAsync(editor, route, withdrawn);
        await ExpectAsync(editor, HttpMethod.Delete, ReviewPath(route, removed), HttpStatusCode.NoContent);
        await ExpectAsync(owner, HttpMethod.Delete, $"{Proposals}/mine/{withdrawn}", HttpStatusCode.NoContent);

        var guest = NewClient();
        foreach (var id in new[] { pending, rejected, removed, withdrawn, Guid.NewGuid() })
        {
            await ExpectAsync(guest, HttpMethod.Put, Mine(id), HttpStatusCode.NotFound, new { score = 2 });
            await ExpectAsync(guest, HttpMethod.Get, Ratings(id), HttpStatusCode.NotFound);
        }
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.experience_rating"));
        await ReviewAsync(editor, route, pending);
        await VoteAsync(guest, pending, 4);
        await WithdrawItineraryAsync(editor, route);
        await ExpectAsync(guest, HttpMethod.Put, Mine(pending), HttpStatusCode.NotFound, new { score = 5 });
        await ExpectAsync(guest, HttpMethod.Get, Ratings(pending), HttpStatusCode.NotFound);
        await ExpectAsync(guest, HttpMethod.Delete, Mine(pending), HttpStatusCode.NoContent);
        await RepublishAsync(editor, route);
        Assert.AreEqual(0, (await GetAsync<ExperienceRatings>(guest, Ratings(pending))).RatingCount);
    }

    [TestMethod]
    public async Task SameSessionReplacesItsOwnVoteAndMayRemoveOnlyThatVote()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var first = await SubmitAsync(owner, Experience(route, stops[0], stops[1]));
        var second = await SubmitAsync(owner, Experience(route, stops[1], stops[2], "Passeggiata"));
        await ReviewAsync(editor, route, first);
        await ReviewAsync(editor, route, second);
        var a = NewClient();
        var b = NewClient();
        await VoteAsync(a, first, 1, "Versione precedente");
        await VoteAsync(a, second, 2, "Altra tappa");
        await VoteAsync(a, first, 5, "  Nuovo giudizio  ");
        await VoteAsync(b, first, 4);
        await VoteAsync(NewClient(), first, 4);
        var other = NewClient();
        await ExpectAsync(other, HttpMethod.Delete, Mine(first), HttpStatusCode.NotFound);
        await ExpectAsync(b, HttpMethod.Delete, Mine(second), HttpStatusCode.NotFound);
        var data = await GetAsync<ExperienceRatings>(other, Ratings(first));
        Assert.IsNull(data.Mine);
        Assert.AreEqual(3, data.RatingCount);
        Assert.AreEqual(4.3m, data.AverageScore);
        Assert.AreEqual("Nuovo giudizio", data.Comments.Single().Comment);
        Assert.IsNull(data.Comments.Single().CommentId);
        Assert.AreEqual(5, (await GetAsync<ExperienceRatings>(a, Ratings(first))).Mine!.Score);

        var variants = (await GetAsync<ItineraryDetail>(other, $"{Public}/{route}")).Variants;
        Assert.AreEqual(4.3m, variants.Single(v => v.Id == first).AverageScore);
        Assert.AreEqual(3, variants.Single(v => v.Id == first).RatingCount);
        Assert.AreEqual(2m, variants.Single(v => v.Id == second).AverageScore);
        var proposals = await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(route));
        Assert.AreEqual(3, proposals.Single(v => v.Stop.Id == first).Stop.RatingCount);
        await ExpectAsync(a, HttpMethod.Delete, Mine(first), HttpStatusCode.NoContent);
        await ExpectAsync(a, HttpMethod.Delete, Mine(first), HttpStatusCode.NotFound);
        var left = await GetAsync<ExperienceRatings>(b, Ratings(first));
        Assert.AreEqual(2, left.RatingCount);
        Assert.AreEqual(4m, left.AverageScore);
        Assert.AreEqual(4, left.Mine!.Score);
        Assert.HasCount(0, left.Comments);
        Assert.AreEqual(2, (await GetAsync<ExperienceRatings>(a, Ratings(second))).Mine!.Score);
    }

    [TestMethod]
    public async Task OnlyTheOwnerCanHideTheCommentAndTheScoreStillCounts()
    {
        var (editor, owner, route, id) = await ApprovedAsync();
        var guest = NewClient();
        var other = await LoginAsync("editor2");
        await VoteAsync(guest, id, 1, "Testo da moderare");
        await VoteAsync(NewClient(), id, 5, "Bel percorso");
        var path = Comments(route, id);
        await ExpectAsync(guest, HttpMethod.Get, path, HttpStatusCode.Unauthorized);
        await ExpectAsync(owner, HttpMethod.Get, path, HttpStatusCode.Forbidden);
        await ExpectAsync(other, HttpMethod.Get, path, HttpStatusCode.NotFound);
        var data = await GetAsync<ExperienceRatings>(editor, path);
        var comment = data.Comments.Single(r => r.Score == 1);
        Assert.IsNotNull(comment.CommentId);
        var hide = $"{path}/{comment.CommentId}/hide";
        var body = new { reason = "  Offensivo  " };
        await ExpectAsync(guest, HttpMethod.Put, hide, HttpStatusCode.Unauthorized, body);
        await ExpectAsync(owner, HttpMethod.Put, hide, HttpStatusCode.Forbidden, body);
        await ExpectAsync(other, HttpMethod.Put, hide, HttpStatusCode.NotFound, body);
        await ExpectAsync(editor, HttpMethod.Put, $"{Comments(Guid.NewGuid(), id)}/{comment.CommentId}/hide",
            HttpStatusCode.NotFound, body);
        await ExpectAsync(editor, HttpMethod.Put, hide, HttpStatusCode.BadRequest, new { });
        await ExpectAsync(editor, HttpMethod.Put, hide, HttpStatusCode.BadRequest, new { reason = "  " });
        Assert.HasCount(2, (await GetAsync<ExperienceRatings>(guest, Ratings(id))).Comments);

        await ExpectAsync(editor, HttpMethod.Put, hide, HttpStatusCode.NoContent, body);
        await ExpectAsync(editor, HttpMethod.Put, hide, HttpStatusCode.NotFound, new { reason = "Sostituzione" });
        var moderated = await GetAsync<ExperienceRatings>(editor, path);
        Assert.AreEqual("Offensivo", moderated.Comments.Single(r => r.Score == 1).HiddenReason);
        Assert.AreEqual((await GetAsync<Identity>(editor, Session)).Id,
            await ScalarAsync<Guid>("SELECT hidden_by FROM fyi.experience_rating WHERE hidden_at IS NOT NULL"));
        foreach (var client in new[] { guest, NewClient() })
        {
            var json = await client.GetStringAsync(Ratings(id));
            foreach (var secret in new[] { "sessionId", "commentId", "Testo da moderare", "hiddenReason", "Offensivo" })
                Assert.DoesNotContain(secret, json);
            var view = JsonSerializer.Deserialize<ExperienceRatings>(json, JsonSerializerOptions.Web)!;
            Assert.AreEqual(2, view.RatingCount);
            Assert.AreEqual(3m, view.AverageScore);
            Assert.AreEqual("Bel percorso", view.Comments.Single().Comment);
        }
        Assert.AreEqual(new PersonalRating(1, null, true), (await GetAsync<ExperienceRatings>(guest, Ratings(id))).Mine);
        await VoteAsync(guest, id, 3, "Testo da moderare");
        var after = await GetAsync<ExperienceRatings>(guest, Ratings(id));
        Assert.IsTrue(after.Mine!.CommentHidden);
        Assert.AreEqual(4m, after.AverageScore);
        Assert.HasCount(1, after.Comments);
        await ExpectAsync(guest, HttpMethod.Delete, Mine(id), HttpStatusCode.NoContent);
        Assert.AreEqual(5m, (await GetAsync<ExperienceRatings>(guest, Ratings(id))).AverageScore);
    }

    [TestMethod]
    public async Task EditingTextInvalidatesAStaleModerationAction()
    {
        var (editor, _, route, id) = await ApprovedAsync();
        var guest = NewClient();
        await VoteAsync(guest, id, 2, "Prima");
        var path = Comments(route, id);
        var original = (await GetAsync<ExperienceRatings>(editor, path)).Comments.Single().CommentId;
        await VoteAsync(guest, id, 3, "Dopo");
        await ExpectAsync(editor, HttpMethod.Put, $"{path}/{original}/hide", HttpStatusCode.NotFound,
            new { reason = "Riferita al testo precedente" });
        var current = await GetAsync<ExperienceRatings>(guest, Ratings(id));
        Assert.AreEqual("Dopo", current.Comments.Single().Comment);
        Assert.AreEqual(1, current.RatingCount);
        await VoteAsync(guest, id, 3, "  ");
        Assert.HasCount(0, (await GetAsync<ExperienceRatings>(guest, Ratings(id))).Comments);
    }

    [TestMethod]
    public async Task ConcurrentVotesFromOneSessionHaveOneRowAndForgedCookiesDoNotOwnIt()
    {
        var (_, _, _, id) = await ApprovedAsync();
        var guest = NewClient();
        await GetAsync<ExperienceRatings>(guest, Ratings(id));
        await Task.WhenAll(Enumerable.Range(1, 5).Select(score => VoteAsync(guest, id, score)));
        var result = await GetAsync<ExperienceRatings>(guest, Ratings(id));
        Assert.AreEqual(1, result.RatingCount);
        Assert.AreEqual((decimal)result.Mine!.Score, result.AverageScore);
        var fake = NewClient();
        fake.DefaultRequestHeaders.Add("Cookie", "gyi.ratings=broken");
        await ExpectAsync(fake, HttpMethod.Delete, Mine(id), HttpStatusCode.NotFound);
        Assert.AreEqual(1L, await ScalarAsync<long>("SELECT count(*) FROM fyi.experience_rating"));
    }
}
