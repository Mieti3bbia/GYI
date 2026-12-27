using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;

namespace FYI.IntegrationTests;

/// <summary>US07 AC02 and AC03, including the price-only payloads sent by earlier clients.</summary>
[TestClass]
public sealed class EconomicPricingTests : ApiTest
{
    // Use the JSON actually sent by clients to distinguish a missing property from an explicit null.
    private static JsonObject Offer(Guid id, Guid[] stops, string? type, decimal? price)
    {
        var input = JsonSerializer.SerializeToNode(Experience(id, stops[0], stops[1]), JsonSerializerOptions.Web)!.AsObject();
        if (type is not null) input["pricingType"] = type;
        if (price is null) input.Remove("price");
        else input["price"] = price.Value;
        return input;
    }

    [TestMethod]
    [DataRow("Paid", "25", "Paid")]
    [DataRow("Paid", "0.01", "Paid")]
    [DataRow("Free", "0", "Free")]
    [DataRow("Free", null, "Free")]
    [DataRow(null, "0", "Free")]
    [DataRow(null, "12.50", "Paid")]
    public async Task PriceAndTypeSurviveSubmissionReviewAndPublication(string? type, string? amount, string expected)
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var price = ParseOptionalDecimal(amount);
        var created = await SendAsync<JsonElement>(actor, HttpMethod.Post, Proposals,
            Offer(id, stops, type, price), HttpStatusCode.Created);
        var proposal = created.GetProperty("id").GetGuid();
        var mine = await GetAsync<JsonElement>(actor, Proposals + "/mine");
        AssertPrice(mine[0].GetProperty("stop"), expected, price ?? 0m);
        var submitted = await GetAsync<JsonElement>(editor, ReviewPath(id));
        AssertPrice(submitted[0].GetProperty("stop"), expected, price ?? 0m);
        Assert.IsTrue(await ScalarAsync<bool>("""
            SELECT pricing_type = @type AND price = @price
            FROM fyi.economic_stop_proposal WHERE id = @id
            """, ("type", expected), ("price", price ?? 0m), ("id", proposal)));

        await ReviewAsync(editor, id, proposal);
        var detail = await GetAsync<JsonElement>(NewClient(), $"{Public}/{id}");
        AssertPrice(detail.GetProperty("variants")[0], expected, price ?? 0m);
    }

    [TestMethod]
    [DataRow("Paid", "0", "price")]
    [DataRow("Paid", null, "price")]
    [DataRow("Paid", "-1", "price")]
    [DataRow("Paid", "0.001", "price")]
    [DataRow("Free", "25", "price")]
    [DataRow("Free", "-1", "price")]
    [DataRow("Unknown", "25", "pricingType")]
    [DataRow(" ", "0", "pricingType")]
    [DataRow(null, "25", "pricingType")]
    public async Task InvalidPricingDoesNotCreateAnOffer(string? type, string? amount, string key)
    {
        var (_, actor, id, stops) = await CreateOpenRouteAsync();
        var input = Offer(id, stops, type, ParseOptionalDecimal(amount));
        if (type is null) input["pricingType"] = null;
        var problem = await SendAsync<JsonElement>(actor, HttpMethod.Post, Proposals, input, HttpStatusCode.BadRequest);
        HasError(problem, key);
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal"));
    }

    [TestMethod]
    [DataRow("price", "\"abc\"")]
    [DataRow("pricingType", "1")]
    public async Task MalformedTariffsReportTheJsonFieldAndDoNotCreateAnOffer(string field, string json)
    {
        var (_, actor, id, stops) = await CreateOpenRouteAsync();
        var input = Offer(id, stops, "Paid", 25m);
        input[field] = JsonNode.Parse(json);
        var problem = await SendAsync<JsonElement>(actor, HttpMethod.Post, Proposals, input, HttpStatusCode.BadRequest);
        HasError(problem, "$." + field);
        Assert.HasCount(0, await GetAsync<EconomicStopProposal[]>(actor, Proposals + "/mine"));
    }

    [TestMethod]
    public async Task APriceChangeRequiresApprovalAndKeepsTheOriginalTariffInHistory()
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var original = Experience(id, stops[0], stops[1]) with { PricingType = "Paid" };
        var proposal = await SubmitAsync(actor, original);
        await ReviewAsync(editor, id, proposal);
        var path = $"{Proposals}/mine/{proposal}";
        var invalid = original with { Revision = 1, Price = 0 };
        var problem = await SendAsync<JsonElement>(actor, HttpMethod.Put, path, invalid, HttpStatusCode.BadRequest);
        HasError(problem, "price");
        var visitor = NewClient();
        var visible = await GetAsync<JsonElement>(visitor, $"{Public}/{id}");
        AssertPrice(visible.GetProperty("variants")[0], "Paid", 12.50m);

        await ExpectAsync(actor, HttpMethod.Put, path, HttpStatusCode.NoContent,
            invalid with { PricingType = "Free" });
        var history = await GetAsync<EconomicStopProposalHistoryEntry[]>(actor, path + "/history");
        Assert.HasCount(3, history);
        Assert.AreEqual(("pending", 2, PricingType.Free, 0m),
            (history[0].Status, history[0].Revision, history[0].Stop.PricingType, history[0].Stop.Price));
        Assert.AreEqual(("approved", PricingType.Paid, 12.50m),
            (history[1].Status, history[1].Stop.PricingType, history[1].Stop.Price));
        var pending = await GetAsync<JsonElement>(visitor, $"{Public}/{id}");
        Assert.AreEqual(0, pending.GetProperty("variants").GetArrayLength());

        await ReviewAsync(editor, id, proposal, revision: 2);
        var approved = await GetAsync<JsonElement>(visitor, $"{Public}/{id}");
        AssertPrice(approved.GetProperty("variants")[0], "Free", 0m);
    }

    [TestMethod]
    public async Task ResubmissionChecksTheChosenTypeAndRetainsTheRejectedOffer()
    {
        var (editor, actor, id, stops) = await CreateOpenRouteAsync();
        var free = Experience(id, stops[0], stops[1]) with { PricingType = "Free", Price = null };
        var original = await SubmitAsync(actor, free);
        await ReviewAsync(editor, id, original, approve: false, reason: "Aggiorna la tariffa");
        var path = $"{Proposals}/mine/{original}/resubmit";
        var paid = free with { PricingType = "Paid", Price = 0 };
        var problem = await SendAsync<JsonElement>(actor, HttpMethod.Post, path, paid, HttpStatusCode.BadRequest);
        HasError(problem, "price");
        await ExpectAsync(actor, HttpMethod.Post, path, HttpStatusCode.Created, paid with { Price = 25m });

        var mine = await GetAsync<EconomicStopProposal[]>(actor, Proposals + "/mine");
        Assert.HasCount(2, mine);
        Assert.AreEqual(PricingType.Free, mine.Single(p => p.Stop.Id == original).Stop.PricingType);
        var resubmitted = mine.Single(p => p.ResubmittedFromId == original);
        Assert.AreEqual((PricingType.Paid, 25m), (resubmitted.Stop.PricingType, resubmitted.Stop.Price));
    }

    [TestMethod]
    public async Task DatabaseRejectsPaidAtZeroEvenOutsideTheController()
    {
        var (_, actor, id, stops) = await CreateOpenRouteAsync();
        var proposal = await SubmitAsync(actor, Experience(id, stops[0], stops[1]));
        var error = await Assert.ThrowsExactlyAsync<PostgresException>(() =>
            ExecuteAsync("UPDATE fyi.economic_stop_proposal SET price = 0 WHERE id = @id", ("id", proposal)));
        Assert.AreEqual("economic_stop_proposal_pricing_check", error.ConstraintName);
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal_history"));
    }

    private static void AssertPrice(JsonElement stop, string expected, decimal price)
    {
        Assert.AreEqual(expected, stop.GetProperty("pricingType").GetString());
        Assert.AreEqual(price, stop.GetProperty("price").GetDecimal());
    }
}
