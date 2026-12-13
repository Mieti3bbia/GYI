using System.Net;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>US09 search and the same segment matching rule at publication time.</summary>
[TestClass]
public sealed class OpportunityTests : ApiTest
{
    private const string Search = Proposals + "/opportunities";
    private const string Area = Proposals + "/activity-area";
    private const string Crossing = Search + "?latitude=0&longitude=0&radiusKm=0.5";
    private static readonly ActivityArea Circle = new(0, 0, 0.5);

    // Both endpoints of the first leg are more than 100 km from the centre.
    private static async Task<Guid[]> CrossingStops(HttpClient editor)
    {
        var stops = new List<Guid>();
        foreach (var longitude in new[] { -1m, 1m, 2m })
        {
            var input = StopInput(stops.Count + 1) with { Latitude = 0, Longitude = longitude };
            stops.Add((await CreateStopAsync(editor, input)).Id);
        }
        return stops.ToArray();
    }

    [TestMethod]
    public async Task OnlyOpenPublishedItinerariesAndIntersectingLegsAppearInVisitOrder()
    {
        var editor = await LoginAsync();
        var actor = await LoginAsync("economicoperator");
        var stops = await CrossingStops(editor);
        await CreateItineraryAsync(editor, stops, open: true, title: "Bozza");
        await CreateItineraryAsync(editor, stops, publish: true, title: "Chiuso");
        var id = await CreateItineraryAsync(editor, stops, open: true, publish: true);

        var match = (await GetAsync<Opportunity[]>(actor, Crossing)).Single();
        Assert.AreEqual(id, match.Id);
        Assert.AreEqual(Editorial.Title, match.Title);
        var leg = match.Segments.Single();
        Assert.AreEqual(stops[0], leg.DepartureStopId);
        Assert.AreEqual(stops[1], leg.ArrivalStopId);
        Assert.AreEqual("Tappa 1", leg.DepartureName);
        Assert.AreEqual("Tappa 2", leg.ArrivalName);
        Assert.AreEqual(0, leg.DistanceKm, 0.000001);
        var nearEnd = await GetAsync<Opportunity[]>(actor, Search + "?latitude=0&longitude=1&radiusKm=1");
        CollectionAssert.AreEqual(stops[..2], nearEnd.Single().Segments.Select(s => s.DepartureStopId).ToArray());
        Assert.HasCount(0, await GetAsync<Opportunity[]>(actor, Search + "?latitude=0&longitude=3&radiusKm=111"));
        Assert.HasCount(0, await GetAsync<Opportunity[]>(actor, Search + "?latitude=1&longitude=0&radiusKm=111"));
        var nearby = await GetAsync<Opportunity[]>(actor, Search + "?latitude=1&longitude=0&radiusKm=112");
        Assert.AreEqual(111.195, nearby.Single().Segments.Single().DistanceKm, 0.001);
        Assert.IsNull((await GetAsync<OperatorInbox>(actor, Inbox)).Area);
        await SetParticipationAsync(editor, id, false);
        Assert.HasCount(0, await GetAsync<Opportunity[]>(actor, Crossing));
    }

    [TestMethod]
    public async Task SearchHandlesTheDateLineAndDoesNotUseTheLongArc()
    {
        var editor = await LoginAsync();
        var actor = await LoginAsync("economicoperator");
        var start = await CreateStopAsync(editor, StopInput(1) with { Latitude = 0, Longitude = 179 });
        var end = await CreateStopAsync(editor, StopInput(2) with { Latitude = 0, Longitude = -179 });
        await CreateItineraryAsync(editor, [start.Id, end.Id], open: true, publish: true);
        Assert.HasCount(0, await GetAsync<Opportunity[]>(actor, Crossing));
        Assert.HasCount(1, await GetAsync<Opportunity[]>(actor, Search + "?latitude=0&longitude=180&radiusKm=1"));
    }

    [TestMethod]
    [DataRow("latitude=0&longitude=0")]
    [DataRow("radiusKm=2")]
    [DataRow("latitude=91&longitude=0&radiusKm=2")]
    [DataRow("latitude=0&longitude=-181&radiusKm=2")]
    [DataRow("latitude=0&longitude=0&radiusKm=0")]
    [DataRow("latitude=0&longitude=0&radiusKm=-1")]
    [DataRow("latitude=NaN&longitude=0&radiusKm=1")]
    [DataRow("latitude=0&longitude=0&radiusKm=Infinity")]
    public async Task InvalidSearchIsRejected(string query) =>
        await ExpectAsync(await LoginAsync("economicoperator"), HttpMethod.Get, Search + "?" + query, HttpStatusCode.BadRequest);

    [TestMethod]
    public async Task OnlyOperatorsCanSearchOrSaveAnArea()
    {
        foreach (var (client, expected) in new[] { (NewClient(), HttpStatusCode.Unauthorized),
                     (await LoginAsync(), HttpStatusCode.Forbidden) })
        {
            await ExpectAsync(client, HttpMethod.Get, Crossing, expected);
            await ExpectAsync(client, HttpMethod.Put, Area, expected, Circle);
            await ExpectAsync(client, HttpMethod.Delete, Area, expected);
        }
    }

    [TestMethod]
    public async Task AreaCanBeReplacedAndClearedIndependentlyOfCapsAndOtherOperators()
    {
        var actor = await LoginAsync("economicoperator");
        var peer = await LoginAsync("economicoperator2");
        await ExpectAsync(actor, HttpMethod.Put, ActivityCaps + "/00144", HttpStatusCode.NoContent);
        await ExpectAsync(actor, HttpMethod.Put, Area, HttpStatusCode.NoContent, Circle);
        var replacement = new ActivityArea(43.55, 13.42, 3.25);
        await ExpectAsync(actor, HttpMethod.Put, Area, HttpStatusCode.NoContent, replacement);
        await ExpectAsync(actor, HttpMethod.Put, Area, HttpStatusCode.BadRequest, new { radiusKm = 2 });
        await ExpectAsync(actor, HttpMethod.Put, Area, HttpStatusCode.BadRequest, Circle with { RadiusKm = 0 });
        Assert.IsNull((await GetAsync<OperatorInbox>(peer, Inbox)).Area);
        await ExpectAsync(peer, HttpMethod.Delete, Area, HttpStatusCode.NoContent);
        var newSession = await LoginAsync("economicoperator");
        Assert.AreEqual(replacement, (await GetAsync<OperatorInbox>(newSession, Inbox)).Area);
        await ExpectAsync(newSession, HttpMethod.Delete, Area, HttpStatusCode.NoContent);
        var inbox = await GetAsync<OperatorInbox>(actor, Inbox);
        Assert.IsNull(inbox.Area);
        Assert.AreEqual("00144", inbox.Caps.Single());
    }

    [TestMethod]
    public async Task RadiusAndCapsShareOneNoticePerOpeningAndRespectPreferences()
    {
        var editor = await LoginAsync();
        var actor = await LoginAsync("economicoperator");
        var peer = await LoginAsync("economicoperator2");
        await ExpectAsync(actor, HttpMethod.Put, Area, HttpStatusCode.NoContent, Circle);
        await ExpectAsync(peer, HttpMethod.Put, Area, HttpStatusCode.NoContent, new ActivityArea(10, 10, 1));
        var id = await CreateItineraryAsync(editor, await CrossingStops(editor), open: true, publish: true);
        var first = (await GetAsync<OperatorInbox>(actor, Inbox)).Notifications.Single();
        Assert.IsTrue(first.MatchedArea);
        Assert.HasCount(0, first.MatchingCaps);
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(peer, Inbox)).Notifications);
        await SetParticipationAsync(editor, id, false);
        await ExpectAsync(actor, HttpMethod.Put, ActivityCaps + "/60121", HttpStatusCode.NoContent);
        await SetParticipationAsync(editor, id, true);
        var notices = (await GetAsync<OperatorInbox>(actor, Inbox)).Notifications;
        Assert.HasCount(2, notices);
        Assert.IsTrue(notices[0].MatchedArea);
        Assert.AreEqual("60121", notices[0].MatchingCaps.Single());
        await ExpectAsync(actor, HttpMethod.Put, Inbox + "/settings", HttpStatusCode.NoContent,
            new { notificationsEnabled = false });
        await SetParticipationAsync(editor, id, false);
        await SetParticipationAsync(editor, id, true);
        Assert.HasCount(2, (await GetAsync<OperatorInbox>(actor, Inbox)).Notifications);
        Assert.HasCount(1, await GetAsync<Opportunity[]>(actor, Crossing));
    }
}
