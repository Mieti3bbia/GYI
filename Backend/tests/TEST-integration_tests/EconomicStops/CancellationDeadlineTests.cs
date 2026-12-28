using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>US11. Exercise the wire format, owner checks and current terms as seen by anonymous visitors.</summary>
[TestClass]
public sealed class CancellationDeadlineTests : ApiTest
{
    private const string Field = "cancellationDeadlineHours";
    private static string Mine(Guid id) => $"{Proposals}/mine/{id}";
    private static string Deadline(Guid id) => Mine(id) + "/cancellation-deadline";
    private static Task SetAsync(HttpClient owner, Guid id, int? hours) =>
        ExpectAsync(owner, HttpMethod.Put, Deadline(id), HttpStatusCode.NoContent,
            new { cancellationDeadlineHours = hours });

    private static async Task<EconomicStopProposal> ProposalAsync(HttpClient owner, Guid id) =>
        (await GetAsync<EconomicStopProposal[]>(owner, Proposals + "/mine")).Single(p => p.Stop.Id == id);

    [TestMethod]
    [DataRow(null)]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(48)]
    [DataRow(int.MaxValue)]
    public async Task OptionalHoursSurviveSubmissionApprovalAndAnonymousConsultation(int? hours)
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var input = JsonSerializer.SerializeToNode(Experience(route, stops[0], stops[1]), JsonSerializerOptions.Web)!.AsObject();
        if (hours.HasValue) input[Field] = hours;
        else input.Remove(Field);
        var created = await SendAsync<JsonElement>(owner, HttpMethod.Post, Proposals, input, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var proposal = await ProposalAsync(owner, id);
        Assert.AreEqual("pending", proposal.Status);
        Assert.AreEqual(hours, proposal.Stop.CancellationDeadlineHours);
        Assert.AreEqual(proposal, (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(route))).Single());
        var visitor = NewClient();
        var path = $"{Public}/{route}";
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(visitor, path)).Variants);
        await ReviewAsync(editor, route, id);
        var data = (await GetAsync<JsonElement>(visitor, path)).GetProperty("variants")[0];
        Assert.AreEqual(hours, data.GetProperty(Field).Deserialize<int?>());
        var summary = await SendAsync<VisitSelection>(visitor, HttpMethod.Post, path + "/summary", new CreateSharedRoute([id]));
        Assert.AreEqual(hours, summary.Experiences.Single().CancellationDeadlineHours);
        Assert.AreEqual(12.50m, summary.TotalPrice);
    }

    [TestMethod]
    [DataRow("-1")]
    [DataRow("0.5")]
    [DataRow("\"domani\"")]
    [DataRow("\"24\"")]
    [DataRow("true")]
    [DataRow("2147483648")]
    public async Task InvalidInputCannotCreateCopyOrChangeAProposal(string json)
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var initial = Experience(route, stops[0], stops[1]) with { CancellationDeadlineHours = 6 };
        var id = await SubmitAsync(owner, initial);
        await ReviewAsync(editor, route, id);
        var before = await ProposalAsync(owner, id);
        var invalid = JsonSerializer.SerializeToNode(initial, JsonSerializerOptions.Web)!.AsObject();
        invalid[Field] = JsonNode.Parse(json);
        var problem = await SendAsync<JsonElement>(owner, HttpMethod.Post, Proposals, invalid, HttpStatusCode.BadRequest);
        HasError(problem, json == "-1" ? Field : "$." + Field);
        invalid["revision"] = 1;
        invalid["price"] = 99;
        await ExpectAsync(owner, HttpMethod.Put, Mine(id), HttpStatusCode.BadRequest, invalid);
        await ExpectAsync(owner, HttpMethod.Put, Deadline(id), HttpStatusCode.BadRequest,
            new { cancellationDeadlineHours = JsonNode.Parse(json) });
        invalid["departureStopId"] = stops[1];
        invalid["arrivalStopId"] = stops[2];
        await ExpectAsync(owner, HttpMethod.Post, Mine(id) + "/copy", HttpStatusCode.BadRequest, invalid);
        Assert.AreEqual(before, (await GetAsync<EconomicStopProposal[]>(owner, Proposals + "/mine")).Single());
        Assert.HasCount(2, await GetAsync<EconomicStopProposalHistoryEntry[]>(owner, Mine(id) + "/history"));
    }

    [TestMethod]
    public async Task OnlyTheOwnerCanSetOrClearHoursAndAnEmptyRequestCannotEraseThem()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var input = Experience(route, stops[0], stops[1]) with { CancellationDeadlineHours = 12 };
        var id = await SubmitAsync(owner, input);
        var before = await ProposalAsync(owner, id);
        var other = await LoginAsync("economicoperator2");
        foreach (var hours in new int?[] { 0, null })
        {
            var update = new { cancellationDeadlineHours = hours };
            await ExpectAsync(NewClient(), HttpMethod.Put, Deadline(id), HttpStatusCode.Unauthorized, update);
            await ExpectAsync(editor, HttpMethod.Put, Deadline(id), HttpStatusCode.Forbidden, update);
            await ExpectAsync(other, HttpMethod.Put, Deadline(id), HttpStatusCode.NotFound, update);
            await ExpectAsync(other, HttpMethod.Put, Mine(id), HttpStatusCode.NotFound,
                input with { Revision = 1, CancellationDeadlineHours = hours });
        }
        await ExpectAsync(owner, HttpMethod.Put, Deadline(id), HttpStatusCode.BadRequest, new { });
        Assert.AreEqual(before, await ProposalAsync(owner, id));
    }

    [TestMethod]
    public async Task ChangingOnlyHoursPreservesApprovalHistoryAndCostEvenForAnExistingLink()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var input = Experience(route, stops[0], stops[1]) with { Availability = [new(1, "10:00", "12:00")] };
        var id = await SubmitAsync(owner, input);
        await SetAsync(owner, id, 12);
        Assert.AreEqual("pending", (await ProposalAsync(owner, id)).Status);
        await ReviewAsync(editor, route, id);
        var reviewedAt = await ScalarAsync<DateTime>("SELECT reviewed_at FROM fyi.economic_stop_proposal WHERE id = @id", ("id", id));
        await SetParticipationAsync(editor, route, false);
        var path = $"{Public}/{route}";
        var reference = await SendAsync<RouteReference>(NewClient(), HttpMethod.Post, path + "/shares",
            new CreateSharedRoute([id]), HttpStatusCode.Created);
        await ExpectAsync(owner, HttpMethod.Put, Mine(id), HttpStatusCode.NoContent,
            input with { Revision = 1, CancellationDeadlineHours = 24 });
        foreach (var hours in new int?[] { 24, 0, null })
        {
            await SetAsync(owner, id, hours);
            var current = await ProposalAsync(owner, id);
            Assert.AreEqual(("approved", 1, hours), (current.Status, current.Revision, current.Stop.CancellationDeadlineHours));
            Assert.AreEqual(hours, (await GetAsync<ItineraryDetail>(NewClient(), path)).Variants.Single().CancellationDeadlineHours);
            var link = await GetAsync<SharedRouteSummary>(NewClient(), $"{Itineraries}/shared/{reference.Reference}");
            Assert.AreEqual(hours, link.Itinerary.Variants.Single().CancellationDeadlineHours);
            Assert.AreEqual(id, link.SelectedExperienceIds.Single());
            Assert.AreEqual(12.50m, link.TotalPrice);
        }
        Assert.AreEqual(reviewedAt, await ScalarAsync<DateTime>(
            "SELECT reviewed_at FROM fyi.economic_stop_proposal WHERE id = @id", ("id", id)));
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(owner, Mine(id) + "/history");
        CollectionAssert.AreEqual(new int?[] { null, 0, 24, 12, 12, null },
            history.Select(entry => entry.Stop.CancellationDeadlineHours).ToArray());
        var empty = await SendAsync<VisitSelection>(NewClient(), HttpMethod.Post, path + "/summary", new CreateSharedRoute([]));
        Assert.AreEqual(0m, empty.TotalPrice);
    }

    [TestMethod]
    public async Task AContentChangeStillRequiresReviewAndLegacyUpdatesKeepTheDeadline()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var input = Experience(route, stops[0], stops[1]) with { CancellationDeadlineHours = 6 };
        var id = await SubmitAsync(owner, input);
        await ReviewAsync(editor, route, id);
        var change = input with { Revision = 1, Price = 8, CancellationDeadlineHours = 3 };
        await ExpectAsync(owner, HttpMethod.Put, Mine(id), HttpStatusCode.NoContent, change);
        var current = await ProposalAsync(owner, id);
        Assert.AreEqual("pending", current.Status);
        Assert.AreEqual(2, current.Revision);
        Assert.AreEqual(3, current.Stop.CancellationDeadlineHours);
        await ExpectAsync(owner, HttpMethod.Put, Mine(id), HttpStatusCode.Conflict, change with { CancellationDeadlineHours = 1 });
        var legacy = JsonSerializer.SerializeToNode(change with { Revision = 2, Price = 7 }, JsonSerializerOptions.Web)!.AsObject();
        legacy.Remove(Field);
        await ExpectAsync(owner, HttpMethod.Put, Mine(id), HttpStatusCode.NoContent, legacy);
        Assert.AreEqual(3, (await ProposalAsync(owner, id)).Stop.CancellationDeadlineHours);
        await ReviewAsync(editor, route, id, revision: 3);
        legacy["revision"] = 3;
        legacy[Field] = null;
        await ExpectAsync(owner, HttpMethod.Put, Mine(id), HttpStatusCode.NoContent, legacy);
        var cleared = await ProposalAsync(owner, id);
        Assert.IsNull(cleared.Stop.CancellationDeadlineHours);
        Assert.AreEqual("approved", cleared.Status);
        Assert.AreEqual(3, cleared.Revision);
    }

    [TestMethod]
    public async Task RejectedSourceKeepsItsDecisionAndCopiesHaveIndependentDeadlines()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var id = await SubmitAsync(owner, Experience(route, stops[0], stops[1]));
        await ReviewAsync(editor, route, id, false, "Aggiornare");
        await SetAsync(owner, id, 36);
        var source = await ProposalAsync(owner, id);
        Assert.AreEqual(("rejected", "Aggiornare"), (source.Status, source.RejectionReason));
        var target = new { itineraryId = route, departureStopId = stops[1], arrivalStopId = stops[2] };
        var copy = await SendAsync<JsonElement>(owner, HttpMethod.Post, Mine(id) + "/copy", target, HttpStatusCode.Created);
        await SetAsync(owner, id, 0);
        Assert.AreEqual(36, (await ProposalAsync(owner, copy.GetProperty("id").GetGuid())).Stop.CancellationDeadlineHours);
        var cleared = JsonSerializer.SerializeToNode(target)!.AsObject();
        cleared[Field] = null;
        var second = await SendAsync<JsonElement>(owner, HttpMethod.Post, Mine(id) + "/copy", cleared, HttpStatusCode.Created);
        Assert.IsNull((await ProposalAsync(owner, second.GetProperty("id").GetGuid())).Stop.CancellationDeadlineHours);
        Assert.AreEqual(0, (await ProposalAsync(owner, id)).Stop.CancellationDeadlineHours);
    }
}
