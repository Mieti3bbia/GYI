using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.IntegrationTests;

/// <summary>
/// Operator revisions, withdrawals, historical snapshots, and cascading changes to their itineraries.
/// </summary>
[TestClass]
public sealed class EconomicLifecycleTests : ApiTest
{
    [TestMethod]
    public async Task RepeatedPendingEditsMoveTheSameProposalAndOnlyItsLatestVersionCanBeApproved()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1], "Prima visita");
        var proposal = await SubmitAsync(economicOperator, input);
        var path = $"{Proposals}/mine/{proposal}";
        var correction = input with
        {
            DepartureStopId = stops[1], ArrivalStopId = stops[2],
            Name = "Visita aggiornata", Revision = 1
        };
        // A revision accidentally sent to the create endpoint must not insert a second proposal.
        await ExpectAsync(economicOperator, HttpMethod.Post, Proposals, HttpStatusCode.BadRequest, correction);
        await ExpectAsync(economicOperator, HttpMethod.Put, path, HttpStatusCode.NoContent, correction);
        await ExpectAsync(economicOperator, HttpMethod.Put, path, HttpStatusCode.NoContent,
            correction with { Price = 8.50m, Revision = 2 });

        var mine = (await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine")).Single();
        var review = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        Assert.AreEqual(mine, review);
        Assert.AreEqual(proposal, review.Stop.Id);
        Assert.AreEqual("pending", review.Status);
        Assert.AreEqual(3, review.Revision);
        Assert.AreEqual(correction.Name, review.Stop.Name);
        Assert.AreEqual(stops[1], review.Stop.DepartureStopId);
        Assert.AreEqual(stops[2], review.Stop.ArrivalStopId);
        Assert.AreEqual(8.50m, review.Stop.Price);
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator, path + "/history");
        CollectionAssert.AreEqual(new[] { 3, 2, 1 }, history.Select(entry => entry.Revision).ToArray());
        await ExpectAsync(editor, HttpMethod.Put, ReviewPath(id, proposal), HttpStatusCode.Conflict,
            new ReviewEconomicStop(true, null, 2));
        await ReviewAsync(editor, id, proposal, revision: 3);
        var detail = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.AreEqual(review.Stop, detail.Variants.Single());
    }

    /// <summary>
    /// Compares edits of pending and approved offers. Each edit increments the version, clears review data,
    /// hides the variant until approval, and keeps the original segment in history.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RevisingAnExperienceArchivesTheOldVersionAndRequiresApproval(bool previouslyApproved)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var original = Experience(id, stops[0], stops[1], "Prima visita");
        var proposal = await SubmitAsync(economicOperator, original);
        if (previouslyApproved) await ReviewAsync(editor, id, proposal);

        var path = $"{Proposals}/mine/{proposal}";
        var revised = Experience(id, stops[1], stops[2], "Visita aggiornata") with
        {
            Price = 23.75m,
            Latitude = 43.534m,
            Longitude = 13.445m,
            Description = "Nuova sala aperta",
            Revision = 1
        };
        await ExpectAsync(economicOperator, HttpMethod.Put, path, HttpStatusCode.NoContent, revised);
        var pending = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        Assert.AreEqual("pending", pending.Status);
        Assert.AreEqual(2, pending.Revision);
        Assert.AreEqual(new EconomicStopVariant(proposal, stops[1], stops[2], revised.Name!, revised.Description!,
            revised.Latitude!.Value, revised.Longitude!.Value, revised.Price!.Value, PricingType.Paid), pending.Stop);
        Assert.AreEqual("Tappa 2", pending.DepartureName);
        Assert.AreEqual("Tappa 3", pending.ArrivalName);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants);
        Assert.IsTrue(await ScalarAsync<bool>("""
            SELECT reviewed_by IS NULL AND reviewed_at IS NULL AND rejection_reason IS NULL
            FROM fyi.economic_stop_proposal WHERE id = @id
            """, ("id", proposal)));

        await ExpectAsync(editor, HttpMethod.Put, ReviewPath(id, proposal), HttpStatusCode.Conflict,
            new ReviewEconomicStop(true, null, 1));
        await ReviewAsync(editor, id, proposal, revision: 2);
        var exposed = (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants.Single();
        Assert.AreEqual(pending.Stop, exposed);

        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator, path + "/history");
        var expectedStatuses = previouslyApproved
            ? new[] { "approved", "pending", "approved", "pending" }
            : new[] { "approved", "pending", "pending" };
        CollectionAssert.AreEqual(expectedStatuses, history.Select(entry => entry.Status).ToArray());
        Assert.AreEqual(2, history[0].Revision);
        Assert.AreEqual(2, history[1].Revision);
        Assert.AreEqual(1, history[^1].Revision);
        Assert.AreEqual(original.Name, history[^1].Stop.Name);
        Assert.AreEqual(original.Price, history[^1].Stop.Price);
        Assert.AreEqual(stops[0], history[^1].Stop.DepartureStopId);
        Assert.AreEqual("Tappa 1", history[^1].DepartureName);
    }

    /// <summary>
    /// Exercises stale, unchanged, malformed, and out-of-scope edits against the current proposal and checks
    /// that its history remains identical.
    /// </summary>
    [TestMethod]
    [DataRow("missing-revision", 400)]
    [DataRow("zero-revision", 400)]
    [DataRow("stale-revision", 409)]
    [DataRow("unchanged", 409)]
    [DataRow("invalid-segment", 400)]
    [DataRow("other-itinerary", 404)]
    public async Task AnInvalidRevisionDoesNotMutateTheProposalOrItsHistory(string defect, int expected)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var proposal = await SubmitAsync(economicOperator, input);
        var path = $"{Proposals}/mine/{proposal}";
        var original = (await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator, path + "/history")).Single();
        var update = input with { Name = "Nuova visita", Revision = 1 };
        update = defect switch
        {
            "missing-revision" => update with { Revision = null },
            "zero-revision" => update with { Revision = 0 },
            "stale-revision" => update with { Revision = 2 },
            "unchanged" => input with { Revision = 1 },
            "invalid-segment" => update with { ArrivalStopId = stops[2] },
            "other-itinerary" => update with
            {
                ItineraryId = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Altro percorso")
            },
            _ => throw new ArgumentOutOfRangeException(nameof(defect))
        };

        await ExpectAsync(economicOperator, HttpMethod.Put, path, (HttpStatusCode)expected, update);
        Assert.AreEqual(original, (await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator, path + "/history")).Single());
    }

    /// <summary>
    /// Withdraws offers before and after approval, checks idempotent retries, and reads their previous states
    /// after the public choice disappears.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task WithdrawingAnExperienceKeepsItsHistoryAndHidesItFromTourists(bool previouslyApproved)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[1], stops[2]);
        var proposal = await SubmitAsync(economicOperator, input);
        if (previouslyApproved) await ReviewAsync(editor, id, proposal);
        var path = $"{Proposals}/mine/{proposal}";

        await ExpectAsync(economicOperator, HttpMethod.Delete, path, HttpStatusCode.NoContent);
        await ExpectAsync(economicOperator, HttpMethod.Delete, path, HttpStatusCode.NoContent);
        await ExpectAsync(economicOperator, HttpMethod.Put, path, HttpStatusCode.Conflict,
            input with { Name = "Tentativo di riattivazione", Revision = 1 });
        await ExpectAsync(editor, HttpMethod.Put, ReviewPath(id, proposal), HttpStatusCode.Conflict,
            new ReviewEconomicStop(true, null));
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants);

        var item = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        Assert.AreEqual("withdrawn", item.Status);
        Assert.AreEqual(stops[1], item.Stop.DepartureStopId);
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator, path + "/history");
        var expected = previouslyApproved ? new[] { "withdrawn", "approved", "pending" } : new[] { "withdrawn", "pending" };
        CollectionAssert.AreEqual(expected, history.Select(entry => entry.Status).ToArray());
    }

    /// <summary>
    /// Checks ownership against a proposal submitted from the second demo operator's session.
    /// </summary>
    [TestMethod]
    [DataRow("history")]
    [DataRow("revise")]
    [DataRow("withdraw")]
    public async Task AnOperatorCannotManageAProposalOwnedByAnotherOperator(string action)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var peer = await LoginAsync("economicoperator2");
        var proposal = await SubmitAsync(peer, input);
        var path = $"{Proposals}/mine/{proposal}";
        switch (action)
        {
            case "history":
                await ExpectAsync(economicOperator, HttpMethod.Get, path + "/history", HttpStatusCode.NotFound);
                break;
            case "revise":
                await ExpectAsync(economicOperator, HttpMethod.Put, path, HttpStatusCode.NotFound,
                    input with { Name = "Tentativo di modifica", Revision = 1 });
                break;
            default:
                await ExpectAsync(economicOperator, HttpMethod.Delete, path, HttpStatusCode.NotFound);
                break;
        }

        Assert.HasCount(0, await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine"));
        var item = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        Assert.AreEqual("Operatore Demo 2", item.OperatorName);
        Assert.AreEqual("pending", item.Status);
        Assert.AreEqual(input.Name, item.Stop.Name);
    }

    /// <summary>
    /// Interleaves submissions and decisions to verify that the operator list follows the last state change
    /// across different statuses.
    /// </summary>
    [TestMethod]
    public async Task OperatorProposalsAreSortedByLastChangeAcrossStatuses()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var approvedLater = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1], "Prima visita"));
        var rejected = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1], "Seconda visita"));
        await ReviewAsync(editor, id, rejected, approve: false, reason: "Non pertinente");
        var pending = await SubmitAsync(economicOperator, Experience(id, stops[1], stops[2], "Terza visita"));
        await ReviewAsync(editor, id, approvedLater);

        var seen = await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine");
        CollectionAssert.AreEqual(new[] { approvedLater, pending, rejected }, seen.Select(item => item.Stop.Id).ToArray());
        CollectionAssert.AreEqual(new[] { "approved", "pending", "rejected" }, seen.Select(item => item.Status).ToArray());
        CollectionAssert.AreEqual(seen.Select(item => item.UpdatedAt).OrderDescending().ToArray(),
            seen.Select(item => item.UpdatedAt).ToArray());
    }

    /// <summary>
    /// Submits two concurrent edits of one version and checks that one wins while the other receives a
    /// conflict.
    /// </summary>
    [TestMethod]
    public async Task ConcurrentRevisionsPreserveExactlyOneNewVersion()
    {
        var (_, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var proposal = await SubmitAsync(economicOperator, input);
        var path = $"{Proposals}/mine/{proposal}";
        var firstWrite = RequestAsync(economicOperator, HttpMethod.Put, path, input with { Name = "Prima", Revision = 1 });
        var secondWrite = RequestAsync(economicOperator, HttpMethod.Put, path, input with { Name = "Seconda", Revision = 1 });
        using var first = await firstWrite;
        using var second = await secondWrite;
        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict },
            new[] { first.StatusCode, second.StatusCode });

        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator, path + "/history");
        CollectionAssert.AreEqual(new[] { 2, 1 }, history.Select(entry => entry.Revision).ToArray());
        Assert.AreEqual(first.StatusCode == HttpStatusCode.NoContent ? "Prima" : "Seconda", history[0].Stop.Name);
        Assert.AreEqual(input.Name, history[1].Stop.Name);
    }

    /// <summary>
    /// Shortens an itinerary and verifies that only proposals on the removed segment become obsolete and
    /// retain their original endpoints in history.
    /// </summary>
    [TestMethod]
    public async Task RouteRevisionObsoletesOnlyProposalsOnRemovedSegments()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var keep = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1], "Esperienza mantenuta"));
        var removedApproved = await SubmitAsync(economicOperator, Experience(id, stops[1], stops[2], "Cantina"));
        var removedPending = await SubmitAsync(economicOperator, Experience(id, stops[1], stops[2], "Parco"));
        await ReviewAsync(editor, id, keep);
        await ReviewAsync(editor, id, removedApproved);

        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.NoContent,
            new RevisePublishedItinerary(Selection(stops[..2]), new ParticipationInput(true)));
        await ExpectAsync(NewClient(), HttpMethod.Get, $"{Public}/{id}", HttpStatusCode.NotFound);
        await PublishAsync(editor, id);

        Assert.AreEqual(keep, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants.Single().Id);
        var list = await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine");
        foreach (var removed in new[] { removedApproved, removedPending })
        {
            Assert.AreEqual("obsolete", list.Single(item => item.Stop.Id == removed).Status);
            var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator, $"{Proposals}/mine/{removed}/history");
            Assert.AreEqual("obsolete", history[0].Status);
            Assert.AreEqual("Tappa 3", history[1].ArrivalName);
            Assert.AreEqual(stops[2], history[1].Stop.ArrivalStopId);
        }
    }

    /// <summary>
    /// Proposes a duplicate itinerary after changing a segment and checks that the itinerary, variant,
    /// and history all roll back together.
    /// </summary>
    [TestMethod]
    public async Task ADuplicateItineraryRollsBackRouteChangesAndProposalArchiving()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        const string takenTitle = "Altro percorso";
        await CreateItineraryAsync(editor, stops[..2], title: takenTitle);
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[1], stops[2]));
        await ReviewAsync(editor, id, proposal);

        var invalid = new RevisePublishedItinerary(Selection(stops[..2]), new ParticipationInput(false),
            Editorial with { Title = takenTitle });
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision",
            invalid, HttpStatusCode.Conflict);

        StringAssert.Contains(problem.GetProperty("detail").GetString(), "nello stesso ordine");
        var original = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.AreEqual(Editorial.Title, original.Title);
        Assert.IsTrue(original.AcceptsEconomicStops);
        CollectionAssert.AreEqual(stops, original.Stops.Select(stop => stop.Id).ToArray());
        Assert.AreEqual(proposal, original.Variants.Single().Id);
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(economicOperator, $"{Proposals}/mine/{proposal}/history");
        CollectionAssert.AreEqual(new[] { "approved", "pending" }, history.Select(entry => entry.Status).ToArray());
    }

    /// <summary>
    /// Creates a rejected proposal with a historical snapshot and notification, then verifies that deleting
    /// its itinerary removes the dependent records.
    /// </summary>
    [TestMethod]
    public async Task DeletingAnItineraryCascadesItsProposalsHistoryAndRejectionNotice()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1]));
        await ReviewAsync(editor, id, proposal, approve: false, reason: "Tappa incompatibile");
        Assert.HasCount(1, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);
        Assert.AreEqual(1L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal_history"));

        await ExpectAsync(editor, HttpMethod.Delete, $"{Itineraries}/{id}", HttpStatusCode.NoContent);

        Assert.HasCount(0, await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine"));
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);
        await ExpectAsync(economicOperator, HttpMethod.Get, $"{Proposals}/mine/{proposal}/history", HttpStatusCode.NotFound);
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal_history"));
    }
}
