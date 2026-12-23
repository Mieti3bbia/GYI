using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>
/// Visitor-facing itinerary data and the workflow from an operator's opportunity to a public experience.
/// </summary>
[TestClass]
public sealed class PublicExperienceTests : ApiTest
{
    /// <summary>
    /// Seeds free and paid offers across multiple segments and verifies the anonymous payload has ordered
    /// fixed stops and only approved choices with exact coordinates and prices.
    /// </summary>
    [TestMethod]
    public async Task AVisitorReceivesOrderedStopsAndMultipleApprovedChoicesPerSegment()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var free = Experience(id, stops[0], stops[1], "Cortile") with
        {
            Price = 0,
            Latitude = 43.515m,
            Longitude = 13.415m
        };
        var paid = Experience(id, stops[0], stops[1], "Laboratorio") with { Price = 15.75m };
        var last = Experience(id, stops[1], stops[2], "Visita guidata") with { Price = 22.25m };
        var approved = new List<Guid>();
        foreach (var experience in new[] { free, paid, last })
        {
            var proposal = await SubmitAsync(economicOperator, experience);
            await ReviewAsync(editor, id, proposal);
            approved.Add(proposal);
        }
        await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1], "Ancora in esame"));
        var rejected = await SubmitAsync(economicOperator, Experience(id, stops[0], stops[1], "Proposta rifiutata"));
        await ReviewAsync(editor, id, rejected, approve: false, reason: "Non pertinente");

        var tourist = NewClient();
        var path = $"{Public}/{id}";
        var detail = await GetAsync<ItineraryDetail>(tourist, path);
        CollectionAssert.AreEqual(stops, detail.Stops.Select(stop => stop.Id).ToArray());
        CollectionAssert.AreEqual(new[] { 43.51m, 43.52m, 43.53m }, detail.Stops.Select(stop => stop.Latitude).ToArray());
        CollectionAssert.AreEqual(new[] { 13.41m, 13.42m, 13.43m }, detail.Stops.Select(stop => stop.Longitude).ToArray());
        CollectionAssert.AreEqual(approved, detail.Variants.Select(stop => stop.Id).ToArray());
        CollectionAssert.AreEqual(new[] { "Cortile", "Laboratorio", "Visita guidata" }, detail.Variants.Select(stop => stop.Name).ToArray());
        CollectionAssert.AreEqual(new[] { 0m, 15.75m, 22.25m }, detail.Variants.Select(stop => stop.Price).ToArray());
        var firstLeg = detail.Segments[0];
        var secondLeg = detail.Segments[1];
        Assert.AreEqual(firstLeg.DepartureStopId, detail.Variants[0].DepartureStopId);
        Assert.AreEqual(firstLeg.ArrivalStopId, detail.Variants[0].ArrivalStopId);
        Assert.AreEqual(firstLeg.DepartureStopId, detail.Variants[1].DepartureStopId);
        Assert.AreEqual(firstLeg.ArrivalStopId, detail.Variants[1].ArrivalStopId);
        Assert.AreEqual(secondLeg.DepartureStopId, detail.Variants[2].DepartureStopId);
        Assert.AreEqual(secondLeg.ArrivalStopId, detail.Variants[2].ArrivalStopId);
        Assert.AreEqual(free.Latitude, detail.Variants[0].Latitude);
        Assert.AreEqual(free.Longitude, detail.Variants[0].Longitude);
        var json = await GetAsync<JsonElement>(tourist, path);
        Assert.IsFalse(json.TryGetProperty("proposals", out _));
        Assert.IsFalse(json.TryGetProperty("averagePrice", out _));
        Assert.IsFalse(json.TryGetProperty("totalPrice", out _));
        var privateDetail = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
        Assert.HasCount(5, privateDetail.Proposals!);
    }

    /// <summary>
    /// Follows an operator's notification through proposal, ownership-scoped review, public availability, and
    /// withdrawal with independent editor, operator, and visitor sessions.
    /// </summary>
    [TestMethod]
    public async Task OpenPublicationFromOneEditorConnectsInboxModerationAndPublicRoute()
    {
        var owner = await LoginAsync("editor2");
        var economicOperator = await LoginAsync("economicoperator");
        var tourist = NewClient();
        await ExpectAsync(economicOperator, HttpMethod.Put, ActivityCaps + "/00144", HttpStatusCode.NoContent);
        var stops = await CreateStopsAsync(owner, "00144", "60121");
        var id = await CreateItineraryAsync(owner, stops, open: true);
        await PublishAsync(owner, id);

        var notice = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.AreEqual(id, notice.ItineraryId);
        Assert.IsTrue(notice.Open);
        var publicPath = $"{Public}/{notice.ItineraryId}";
        var leg = (await GetAsync<ItineraryDetail>(tourist, publicPath)).Segments.Single();
        var input = Experience(leg.ItineraryId, leg.DepartureStopId, leg.ArrivalStopId);
        var proposal = await SubmitAsync(economicOperator, input);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(tourist, publicPath)).Variants);

        await ExpectAsync(await LoginAsync(), HttpMethod.Put, ReviewPath(id, proposal), HttpStatusCode.NotFound,
            new ReviewEconomicStop(true, null));
        await ReviewAsync(owner, id, proposal);
        Assert.AreEqual(proposal, (await GetAsync<ItineraryDetail>(tourist, publicPath)).Variants.Single().Id);

        await ExpectAsync(economicOperator, HttpMethod.Delete, $"{Proposals}/mine/{proposal}", HttpStatusCode.NoContent);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(tourist, publicPath)).Variants);
        Assert.AreEqual("withdrawn", (await GetAsync<EconomicStopProposal[]>(owner, ReviewPath(id))).Single().Status);
    }
}
