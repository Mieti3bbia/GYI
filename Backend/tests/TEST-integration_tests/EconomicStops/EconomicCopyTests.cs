using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.IntegrationTests;

/// <summary>Checks copy destinations, optional field overrides and preservation of the source proposal.</summary>
[TestClass]
public sealed class EconomicCopyTests : ApiTest
{
    [TestMethod]
    public async Task CopyAllowsPartialChangesBeforeSubmissionAndLeavesTheOriginalIntact()
    {
        var (editor, actor, route, stops) = await CreateOpenRouteAsync();
        var original = Experience(route, stops[0], stops[1], "Esperienza pending") with
        {
            Price = 25m, DurationMinutes = 90,
            Availability = [new(1, "09:00", "12:00"), new(1, "15:00", "18:00"), new(6, "10:00", "13:00")]
        };
        var source = await SubmitAsync(actor, original);
        var response = await SendAsync<JsonElement>(actor, HttpMethod.Post, $"{Proposals}/mine/{source}/copy",
            new { itineraryId = route, departureStopId = stops[1], arrivalStopId = stops[2],
                name = "Titolo modificato", price = 40 }, HttpStatusCode.Created);

        var copyId = response.GetProperty("id").GetGuid();
        var mine = await GetAsync<EconomicStopProposal[]>(actor, Proposals + "/mine");
        Assert.HasCount(2, mine);
        var copy = mine.Single(p => p.Stop.Id == copyId);
        var unchanged = mine.Single(p => p.Stop.Id == source);
        Assert.AreEqual((original.Name, 25m, 1), (unchanged.Stop.Name, unchanged.Stop.Price, unchanged.Revision));
        Assert.AreEqual(("Titolo modificato", 40m, PricingType.Paid), (copy.Stop.Name, copy.Stop.Price, copy.Stop.PricingType));
        Assert.AreEqual((source, "pending", 1), (copy.CopiedFromId!.Value, copy.Status, copy.Revision));
        Assert.AreEqual((original.Description, original.Latitude, original.Longitude, original.DurationMinutes),
            (copy.Stop.Description, copy.Stop.Latitude, copy.Stop.Longitude, copy.Stop.DurationMinutes));
        CollectionAssert.AreEqual(original.Availability, copy.Stop.Availability);
        var review = await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(route));
        Assert.AreEqual(40m, review.Single(p => p.Stop.Id == copyId).Stop.Price);
        Assert.HasCount(1, await GetAsync<EconomicStopProposalHistoryEntry[]>(actor, $"{Proposals}/mine/{copyId}/history"));
    }

    [TestMethod]
    [DataRow("price", "-5", "price")]
    [DataRow("price", "0.001", "price")]
    [DataRow("price", "null", "price")]
    [DataRow("price", "\"abc\"", "$.price")]
    [DataRow("pricingType", "\"Unknown\"", "pricingType")]
    [DataRow("pricingType", "null", "pricingType")]
    [DataRow("description", "null", "description")]
    [DataRow("name", "\" \"", "name")]
    [DataRow("latitude", "91", "latitude")]
    [DataRow("longitude", "null", "longitude")]
    [DataRow("durationMinutes", "0", "durationMinutes")]
    [DataRow("availability", """[{"day":1,"start":"09:00","end":"08:00"}]""", "availability")]
    [DataRow("availability", """[{"day":1,"start":"08:30","end":"10:00"},{"day":1,"start":"09:00","end":"12:00"}]""", "availability")]
    public async Task InvalidChangesNeverCreateACopy(string property, string json, string expectedField)
    {
        var (_, actor, id, stops) = await CreateOpenRouteAsync();
        var source = await SubmitAsync(actor, Experience(id, stops[0], stops[1]));
        var body = new JsonObject
        {
            ["itineraryId"] = id, ["departureStopId"] = stops[1], ["arrivalStopId"] = stops[2],
            [property] = JsonNode.Parse(json)
        };
        var problem = await SendAsync<JsonElement>(actor, HttpMethod.Post, $"{Proposals}/mine/{source}/copy",
            body, HttpStatusCode.BadRequest);
        HasError(problem, expectedField);
        Assert.AreEqual(1L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal"));
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal_history"));
    }

    [TestMethod]
    public async Task CanReplaceAllDetailsAndClearOptionalFieldsWhenCopying()
    {
        var (editor, actor, route, stops) = await CreateOpenRouteAsync();
        var destination = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Altro percorso");
        var source = await SubmitAsync(actor, Experience(route, stops[0], stops[1]) with
        {
            DurationMinutes = 90, Availability = [new(1, "09:00", "12:00")]
        });
        await ReviewAsync(editor, route, source);
        var path = $"{Proposals}/mine/{source}/copy";
        var updated = new
        {
            itineraryId = destination, departureStopId = stops[0], arrivalStopId = stops[1],
            name = "  Visita libera  ", description = "  Incontro in piazza  ", latitude = 42.8m, longitude = 13.6m,
            pricingType = "Free", durationMinutes = (int?)45,
            availability = new[] { new EconomicStopTimeRange(5, "12:00", "14:00") }
        };
        var response = await SendAsync<JsonElement>(actor, HttpMethod.Post, path, updated, HttpStatusCode.Created);
        var copyId = response.GetProperty("id").GetGuid();
        var cleared = await SendAsync<JsonElement>(actor, HttpMethod.Post, path,
            updated with { durationMinutes = null, availability = null! }, HttpStatusCode.Created);
        var mine = await GetAsync<EconomicStopProposal[]>(actor, Proposals + "/mine");
        var copy = mine.Single(p => p.Stop.Id == copyId);
        Assert.AreEqual(destination, copy.ItineraryId);
        Assert.AreEqual(("Visita libera", "Incontro in piazza", 42.8m, 13.6m),
            (copy.Stop.Name, copy.Stop.Description, copy.Stop.Latitude, copy.Stop.Longitude));
        Assert.AreEqual((PricingType.Free, 0m), (copy.Stop.PricingType, copy.Stop.Price));
        Assert.AreEqual(45, copy.Stop.DurationMinutes);
        CollectionAssert.AreEqual(updated.availability, copy.Stop.Availability);
        var withoutTiming = mine.Single(p => p.Stop.Id == cleared.GetProperty("id").GetGuid()).Stop;
        Assert.IsNull(withoutTiming.Availability);
        Assert.IsNull(withoutTiming.DurationMinutes);
        var original = mine.Single(p => p.Stop.Id == source);
        Assert.AreEqual(("approved", PricingType.Paid, 12.50m), (original.Status, original.Stop.PricingType, original.Stop.Price));
        Assert.AreEqual(90, original.Stop.DurationMinutes);
        Assert.AreEqual(1, original.Stop.Availability!.Single().Day);
    }

    [TestMethod]
    [DataRow("Paid", 0)]
    [DataRow("Free", 25)]
    public async Task ContradictoryPricesAreRejectedOnCopy(string type, int amount)
    {
        var (_, actor, id, stops) = await CreateOpenRouteAsync();
        var source = await SubmitAsync(actor, Experience(id, stops[0], stops[1]));
        var problem = await SendAsync<JsonElement>(actor, HttpMethod.Post, $"{Proposals}/mine/{source}/copy",
            new { itineraryId = id, departureStopId = stops[1], arrivalStopId = stops[2],
                pricingType = type, price = amount }, HttpStatusCode.BadRequest);
        HasError(problem, "price");
        Assert.HasCount(1, await GetAsync<EconomicStopProposal[]>(actor, Proposals + "/mine"));
    }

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
        Assert.AreEqual(original.Stop.PricingType, copy.Stop.PricingType);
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
