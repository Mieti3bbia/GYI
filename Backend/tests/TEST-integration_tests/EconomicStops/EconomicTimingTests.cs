using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>Verifies weekly time slots and duration through submission, revision, review and public reads.</summary>
[TestClass]
public sealed class EconomicTimingTests : ApiTest
{
    [TestMethod]
    public async Task TimingSurvivesRevisionsHistoryAndPublicApproval()
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var ranges = new EconomicStopTimeRange?[]
        {
            new(2, "14:00", "16:00"), new(1, "10:00", "12:00"), new(1, "12:00", "13:00")
        };
        var input = Experience(id, stops[0], stops[1]) with { Availability = ranges, DurationMinutes = 90 };
        var proposal = await SubmitAsync(operatorClient, input);
        var path = $"{Proposals}/mine/{proposal}";
        var operatorView = (await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine")).Single();
        var editorView = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        CollectionAssert.AreEqual(new[] { ranges[1], ranges[2], ranges[0] }, operatorView.Stop.Availability);
        CollectionAssert.AreEqual(operatorView.Stop.Availability, editorView.Stop.Availability);
        Assert.AreEqual(90, editorView.Stop.DurationMinutes);

        await ExpectAsync(operatorClient, HttpMethod.Put, path, HttpStatusCode.Conflict,
            input with { Revision = 1 });
        await ExpectAsync(operatorClient, HttpMethod.Put, path, HttpStatusCode.NoContent,
            input with { Revision = 1, DurationMinutes = 45, Availability = [] });
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(operatorClient, path + "/history");
        Assert.HasCount(0, history[0].Stop.Availability!);
        Assert.AreEqual(45, history[0].Stop.DurationMinutes);
        CollectionAssert.AreEqual(operatorView.Stop.Availability, history[1].Stop.Availability);
        Assert.AreEqual(90, history[1].Stop.DurationMinutes);

        await ReviewAsync(editor, id, proposal, revision: 2);
        var published = (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants.Single();
        Assert.HasCount(0, published.Availability!);
        Assert.AreEqual(45, published.DurationMinutes);
    }

    [TestMethod]
    public async Task LegacyHistoryAndResubmissionRetainOptionalTiming()
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var original = Experience(id, stops[0], stops[1]);
        var proposal = await SubmitAsync(operatorClient, original);
        await ReviewAsync(editor, id, proposal, approve: false, reason: "Aggiornare");
        await ExecuteAsync("""
            UPDATE fyi.economic_stop_proposal_history
            SET snapshot = snapshot - 'availability' - 'duration_minutes'
            WHERE proposal_id = @id
            """, ("id", proposal));
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(operatorClient,
            $"{Proposals}/mine/{proposal}/history");
        Assert.IsNull(history[^1].Stop.Availability);
        Assert.IsNull(history[^1].Stop.DurationMinutes);

        var input = original with { Availability = [new(7, "09:00", "10:00")], DurationMinutes = 30 };
        var response = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post,
            $"{Proposals}/mine/{proposal}/resubmit", input, HttpStatusCode.Created);
        var resubmittedId = response.GetProperty("id").GetGuid();
        var resubmitted = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id)))
            .Single(item => item.Stop.Id == resubmittedId);
        CollectionAssert.AreEqual(input.Availability, resubmitted.Stop.Availability);
        Assert.AreEqual(30, resubmitted.Stop.DurationMinutes);
    }
}
