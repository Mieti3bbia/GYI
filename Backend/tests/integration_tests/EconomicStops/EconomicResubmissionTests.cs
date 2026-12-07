using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>Exercises the rejected proposal workflow against the real API and PostgreSQL.</summary>
[TestClass]
public sealed class EconomicResubmissionTests : ApiTest
{
    [TestMethod]
    public async Task ResubmissionCreatesALinkedPendingProposalAndPreservesTheRejection()
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var originalId = await RejectAsync(editor, operatorClient, input);
        var original = (await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine")).Single();
        var historyPath = $"{Proposals}/mine/{originalId}/history";
        var originalHistory = await GetAsync<EconomicStopProposalHistoryEntry[]>(operatorClient, historyPath);

        var corrected = input with
        {
            Name = "Degustazione in cantina",
            Price = 8.50m,
            DepartureStopId = stops[1],
            ArrivalStopId = stops[2]
        };
        var newId = await ResubmitAsync(operatorClient, originalId, corrected);
        Assert.AreNotEqual(originalId, newId);
        var items = await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id));
        Assert.AreEqual(original, items.Single(proposal => proposal.Stop.Id == originalId));
        Assert.AreEqual("rejected", original.Status);
        Assert.AreEqual("Orari da correggere", original.RejectionReason);
        var pending = items.Single(proposal => proposal.Stop.Id == newId);
        Assert.AreEqual(originalId, pending.ResubmittedFromId);
        Assert.AreEqual("pending", pending.Status);
        Assert.AreEqual(1, pending.Revision);
        Assert.IsNull(pending.RejectionReason);
        Assert.AreEqual(corrected.Name, pending.Stop.Name);
        Assert.AreEqual(corrected.Price, pending.Stop.Price);
        Assert.AreEqual(stops[1], pending.Stop.DepartureStopId);
        Assert.AreEqual(stops[2], pending.Stop.ArrivalStopId);
        CollectionAssert.AreEqual(originalHistory,
            await GetAsync<EconomicStopProposalHistoryEntry[]>(operatorClient, historyPath));
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants);

        await ReviewAsync(editor, id, newId);
        Assert.AreEqual(newId, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants.Single().Id);
        await ExpectAsync(editor, HttpMethod.Delete, $"{Itineraries}/{id}", HttpStatusCode.NoContent);
        Assert.HasCount(0, await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine"));
    }

    [TestMethod]
    public async Task ASecondResubmissionRequiresThePriorOneToBeRejected()
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var original = await RejectAsync(editor, operatorClient, input);
        var first = await ResubmitAsync(operatorClient, original, input);

        var pendingConflict = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post,
            ResubmissionPath(original), input, HttpStatusCode.Conflict);
        StringAssert.Contains(pendingConflict.GetProperty("detail").GetString()!, "già stata riproposta");
        await ReviewAsync(editor, id, first, approve: false, reason: "Dati da correggere");
        var second = await ResubmitAsync(operatorClient, original, input with { Price = 0 });
        await ReviewAsync(editor, id, second);

        await ExpectAsync(operatorClient, HttpMethod.Post, ResubmissionPath(original), HttpStatusCode.Conflict, input);
        var proposals = await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine");
        Assert.HasCount(3, proposals);
        Assert.AreEqual(original, proposals.Single(item => item.Stop.Id == second).ResubmittedFromId);
    }

    [TestMethod]
    public async Task ConcurrentResubmissionsCreateOnlyOneNewProposal()
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var original = await RejectAsync(editor, operatorClient, input);
        var path = ResubmissionPath(original);

        var firstWrite = RequestAsync(operatorClient, HttpMethod.Post, path, input);
        var secondWrite = RequestAsync(operatorClient, HttpMethod.Post, path, input);
        using var first = await firstWrite;
        using var second = await secondWrite;
        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
            new[] { first.StatusCode, second.StatusCode });
        var proposals = await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine");
        Assert.HasCount(2, proposals);
        Assert.AreEqual("pending", proposals.Single(item => item.ResubmittedFromId == original).Status);
    }

    [TestMethod]
    [DataRow("pending")]
    [DataRow("approved")]
    [DataRow("withdrawn")]
    public async Task OnlyARejectedProposalCanBeResubmitted(string state)
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var proposal = await SubmitAsync(operatorClient, input);
        if (state == "approved") await ReviewAsync(editor, id, proposal);
        if (state == "withdrawn")
            await ExpectAsync(operatorClient, HttpMethod.Delete, $"{Proposals}/mine/{proposal}", HttpStatusCode.NoContent);

        var problem = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post,
            ResubmissionPath(proposal), input, HttpStatusCode.Conflict);
        StringAssert.Contains(problem.GetProperty("detail").GetString()!, "solo una proposta rifiutata");
        Assert.AreEqual(state, (await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine")).Single().Status);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AClosedOrUnpublishedItineraryCannotReceiveAResubmission(bool unpublished)
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var proposal = await RejectAsync(editor, operatorClient, input);
        if (unpublished)
        {
            await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.NoContent,
                new RevisePublishedItinerary(Selection(stops), new ParticipationInput(true),
                    Editorial with { Title = "Itinerario in revisione" }));
        }
        else
        {
            await SetParticipationAsync(editor, id, false);
        }

        var problem = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post,
            ResubmissionPath(proposal), input, HttpStatusCode.Conflict);
        StringAssert.Contains(problem.GetProperty("detail").GetString()!, "partecipazione");
        Assert.AreEqual("rejected", (await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine")).Single().Status);
    }

    [TestMethod]
    [DataRow("name")]
    [DataRow("price")]
    [DataRow("segment")]
    public async Task ResubmissionChecksTheSameFieldsAndSegmentsAsFirstSubmission(string field)
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var proposal = await RejectAsync(editor, operatorClient, input);
        var invalid = field switch
        {
            "name" => input with { Name = " " },
            "price" => input with { Price = -1m },
            _ => input with { DepartureStopId = stops[1], ArrivalStopId = stops[0] }
        };

        var problem = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post,
            ResubmissionPath(proposal), invalid, HttpStatusCode.BadRequest);
        HasError(problem, field);
        Assert.AreEqual(proposal, (await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine")).Single().Stop.Id);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ResubmissionRequiresTheOriginalOwnerAndItinerary(bool otherOwner)
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        var proposal = await RejectAsync(editor, operatorClient, input);
        if (otherOwner)
        {
            var otherOperator = await InsertOtherOperatorAsync();
            await ExecuteAsync("UPDATE fyi.economic_stop_proposal SET operator_id = @actor WHERE id = @id",
                ("actor", otherOperator), ("id", proposal));
        }
        else
        {
            var otherItinerary = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Altro percorso");
            input = input with { ItineraryId = otherItinerary };
        }

        await ExpectAsync(operatorClient, HttpMethod.Post, ResubmissionPath(proposal), HttpStatusCode.NotFound, input);
        Assert.AreEqual(proposal, (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single().Stop.Id);
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal WHERE resubmitted_from_id = @id",
            ("id", proposal)));
    }

    private static async Task<Guid> RejectAsync(HttpClient editor, HttpClient operatorClient, ProposeEconomicStop input)
    {
        var proposal = await SubmitAsync(operatorClient, input);
        await ReviewAsync(editor, input.ItineraryId, proposal, approve: false, reason: "Orari da correggere");
        return proposal;
    }

    private static string ResubmissionPath(Guid proposal) => $"{Proposals}/mine/{proposal}/resubmit";

    private static async Task<Guid> ResubmitAsync(HttpClient operatorClient, Guid proposal, ProposeEconomicStop input)
    {
        var created = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post,
            ResubmissionPath(proposal), input, HttpStatusCode.Created);
        Assert.AreEqual("pending", created.GetProperty("status").GetString());
        return created.GetProperty("id").GetGuid();
    }
}
