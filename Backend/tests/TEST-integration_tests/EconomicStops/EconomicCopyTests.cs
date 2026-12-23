using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

[TestClass]
public sealed class EconomicCopyTests : ApiTest
{
    [TestMethod]
    [DataRow("pending")]
    [DataRow("approved")]
    [DataRow("rejected")]
    [DataRow("withdrawn")]
    [DataRow("removed")]
    [DataRow("obsolete")]
    public async Task CopiesOwnedProposalInAnyStateAndPreservesOriginal(string status)
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]) with
        {
            Price = status == "pending" ? 0 : 12.50m, DurationMinutes = 75,
            Availability = [new(1, "09:00", "12:00"), new(5, "14:00", "16:00")]
        };
        var originalId = await SubmitAsync(operatorClient, input);
        await ExecuteAsync("UPDATE fyi.economic_stop_proposal SET status = @status WHERE id = @id",
            ("status", status), ("id", originalId));
        var before = (await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine")).Single();
        var historyPath = $"{Proposals}/mine/{originalId}/history";
        var historyBefore = await GetAsync<JsonElement>(operatorClient, historyPath);

        var copyId = await CopyAsync(operatorClient, originalId, new(id, stops[1], stops[2]));
        var rows = await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine");
        var original = rows.Single(row => row.Stop.Id == originalId);
        var copy = rows.Single(row => row.Stop.Id == copyId);
        Assert.AreEqual(before.Status, original.Status);
        Assert.AreEqual(before.UpdatedAt, original.UpdatedAt);
        Assert.AreEqual(before.Revision, original.Revision);
        Assert.AreEqual(historyBefore.ToString(), (await GetAsync<JsonElement>(operatorClient, historyPath)).ToString());
        Assert.AreEqual("pending", copy.Status);
        Assert.AreEqual(1, copy.Revision);
        Assert.AreEqual(originalId, copy.CopiedFromId);
        Assert.IsNotNull(copy.CopiedAt);
        Assert.AreEqual(original.Stop.Name, copy.Stop.Name);
        Assert.AreEqual(original.Stop.Description, copy.Stop.Description);
        Assert.AreEqual(original.Stop.Latitude, copy.Stop.Latitude);
        Assert.AreEqual(original.Stop.Longitude, copy.Stop.Longitude);
        Assert.AreEqual(original.Stop.Price, copy.Stop.Price);
        Assert.AreEqual(original.Stop.DurationMinutes, copy.Stop.DurationMinutes);
        CollectionAssert.AreEqual(original.Stop.Availability, copy.Stop.Availability);
        Assert.AreEqual(stops[1], copy.Stop.DepartureStopId);
        Assert.AreEqual(stops[2], copy.Stop.ArrivalStopId);
        Assert.IsNull(copy.ResubmittedFromId);
        Assert.IsNull(copy.RejectionReason);
        await ReviewAsync(editor, id, copyId);
        Assert.IsTrue((await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants
            .Any(variant => variant.Id == copyId));
    }

    [TestMethod]
    public async Task AnotherItineraryCanUseSameEndpointsAndKeepsSourceIdAfterDeletion()
    {
        var (editor, operatorClient, sourceRoute, stops) = await CreateOpenRouteAsync();
        var originalId = await SubmitAsync(operatorClient, Experience(sourceRoute, stops[0], stops[1]));
        var destination = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Altro percorso");
        var copyId = await CopyAsync(operatorClient, originalId, new(destination, stops[0], stops[1]));
        await ExpectAsync(editor, HttpMethod.Delete, $"{Itineraries}/{sourceRoute}", HttpStatusCode.NoContent);
        var copy = (await GetAsync<EconomicStopProposal[]>(operatorClient, Proposals + "/mine")).Single();
        Assert.AreEqual(copyId, copy.Stop.Id);
        Assert.AreEqual(originalId, copy.CopiedFromId);
        Assert.IsNotNull(copy.CopiedAt);
    }

    [TestMethod]
    public async Task InvalidCopiesAreRejectedWithoutInsertingRows()
    {
        var (editor, operatorClient, id, stops) = await CreateOpenRouteAsync();
        var source = await SubmitAsync(operatorClient, Experience(id, stops[0], stops[1]));
        var otherOperator = await LoginAsync("economicoperator2");
        var valid = new CopyEconomicStop(id, stops[1], stops[2]);
        var path = $"{Proposals}/mine/{source}/copy";
        var same = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post, path,
            new CopyEconomicStop(id, stops[0], stops[1]), HttpStatusCode.Conflict);
        StringAssert.Contains(same.GetProperty("detail").GetString()!, "segmento diverso");
        var invalid = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post, path,
            new CopyEconomicStop(id, stops[0], stops[2]), HttpStatusCode.BadRequest);
        HasError(invalid, "segment");
        var foreign = await SendAsync<JsonElement>(otherOperator, HttpMethod.Post, path, valid, HttpStatusCode.NotFound);
        StringAssert.Contains(foreign.GetProperty("detail").GetString()!, "non trovato");
        await SetParticipationAsync(editor, id, false);
        var closed = await SendAsync<JsonElement>(operatorClient, HttpMethod.Post, path, valid, HttpStatusCode.Conflict);
        StringAssert.Contains(closed.GetProperty("detail").GetString()!, "chiusa");
        Assert.AreEqual(1L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal"));
    }

    private static async Task<Guid> CopyAsync(HttpClient client, Guid source, CopyEconomicStop destination)
    {
        var response = await SendAsync<JsonElement>(client, HttpMethod.Post,
            $"{Proposals}/mine/{source}/copy", destination, HttpStatusCode.Created);
        Assert.AreEqual("pending", response.GetProperty("status").GetString());
        return response.GetProperty("id").GetGuid();
    }
}
