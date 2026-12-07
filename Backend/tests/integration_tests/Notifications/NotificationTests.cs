using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>
/// Operator activity CAPs, delivery preferences, inbox ownership, and PostgreSQL notification triggers.
/// </summary>
[TestClass]
public sealed class NotificationTests : ApiTest
{
    /// <summary>
    /// Checks set semantics for repeated adds and removes, numeric sort order, and five-digit formatting
    /// across separate sessions.
    /// </summary>
    [TestMethod]
    public async Task ActivityCapsAreSortedUniqueAndPreserveLeadingZeroes()
    {
        var economicOperator = await LoginAsync("economicoperator");
        foreach (var cap in new[] { "99999", "00144", "60121", "00001", "00144" })
        {
            await AddCapAsync(economicOperator, cap);
        }

        var inbox = await GetAsync<OperatorInbox>(economicOperator, Inbox);
        CollectionAssert.AreEqual(new[] { "00001", "00144", "60121", "99999" }, inbox.Caps.ToArray());
        Assert.IsTrue(inbox.NotificationsEnabled);
        Assert.HasCount(0, inbox.Notifications);
        await RemoveCapAsync(economicOperator, "00144");
        await RemoveCapAsync(economicOperator, "00144");

        var newSession = await LoginAsync("economicoperator");
        CollectionAssert.AreEqual(new[] { "00001", "60121", "99999" },
            (await GetAsync<OperatorInbox>(newSession, Inbox)).Caps.ToArray());
    }

    /// <summary>
    /// Exercises invalid path values for both CAP actions and reads the original activity area back after
    /// validation fails.
    /// </summary>
    [TestMethod]
    [DataRow("00000", true)]
    [DataRow("1234", true)]
    [DataRow("123456", true)]
    [DataRow("12A45", true)]
    [DataRow("01 44", true)]
    [DataRow("１２３４５", true)]
    [DataRow("00000", false)]
    [DataRow("1234", false)]
    [DataRow("12A45", false)]
    public async Task InvalidActivityCapsAreRejectedWithoutChangingPreferences(string cap, bool add)
    {
        var economicOperator = await LoginAsync("economicoperator");
        await AddCapAsync(economicOperator, "00144");
        var problem = await SendAsync<JsonElement>(economicOperator, add ? HttpMethod.Put : HttpMethod.Delete,
            $"{ActivityCaps}/{Uri.EscapeDataString(cap)}", expected: HttpStatusCode.BadRequest);

        HasError(problem, "cap");
        Assert.AreEqual("00144", (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Caps.Single());
    }

    /// <summary>
    /// Publishes a route with duplicate matching stops and verifies one notification with distinct sorted
    /// CAPs even after a confirmation retry.
    /// </summary>
    [TestMethod]
    public async Task PublicationNotifiesAnOperatorOnceWithEveryMatchingCap()
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        await AddCapAsync(economicOperator, "60121");
        await AddCapAsync(economicOperator, "99999");
        await AddCapAsync(economicOperator, "00144");
        var stops = await CreateStopsAsync(editor, "60121", "00144", "00144", "60122");
        var id = await CreateItineraryAsync(editor, stops, open: true);
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);

        await PublishAsync(editor, id);
        await PublishAsync(editor, id);

        var notice = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.AreEqual(id, notice.ItineraryId);
        Assert.AreEqual(Editorial.Title, notice.ItineraryTitle);
        CollectionAssert.AreEqual(new[] { "00144", "60121" }, notice.MatchingCaps.ToArray());
        Assert.IsTrue(notice.Open);
        Assert.IsFalse(notice.Read);
        Assert.IsNull(notice.ProposalName);
        Assert.IsNull(notice.RejectionReason);
        await RemoveCapAsync(economicOperator, "00144");
        CollectionAssert.AreEqual(new[] { "00144", "60121" },
            (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single().MatchingCaps.ToArray());
    }

    /// <summary>
    /// Varies activity, publication, and participation conditions to check that a notice requires a match on
    /// a currently active CAP.
    /// </summary>
    [TestMethod]
    [DataRow("no-caps")]
    [DataRow("nearby-cap")]
    [DataRow("removed-cap")]
    [DataRow("closed")]
    [DataRow("draft")]
    public async Task OnlyAnOpenPublishedItineraryWithAMatchingActiveCapGeneratesANotice(string state)
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        switch (state)
        {
            case "no-caps":
                break;
            case "nearby-cap":
                await AddCapAsync(economicOperator, "00145");
                break;
            default:
                await AddCapAsync(economicOperator, "00144");
                break;
        }
        if (state == "removed-cap") await RemoveCapAsync(economicOperator, "00144");
        var stops = await CreateStopsAsync(editor, "00144", "60121");
        await CreateItineraryAsync(editor, stops, open: state != "closed", publish: state != "draft");

        Assert.HasCount(0, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.itinerary_notification"));
    }

    /// <summary>
    /// Changes a setting across independent sessions to check persistence, preservation of earlier messages,
    /// and delivery on subsequent publications.
    /// </summary>
    [TestMethod]
    public async Task TurningOffOpportunityNotificationsAffectsFuturePublicationAndPersistsAcrossSessions()
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        await AddCapAsync(economicOperator, "60121");
        var stops = await CreateStopsAsync(editor);
        var first = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Prima visita");
        Assert.AreEqual(first, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single().ItineraryId);

        await SetNotificationsAsync(economicOperator, false);
        await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Visita silenziosa");
        var newSession = await LoginAsync("economicoperator");
        var disabled = await GetAsync<OperatorInbox>(newSession, Inbox);
        Assert.IsFalse(disabled.NotificationsEnabled);
        Assert.AreEqual(first, disabled.Notifications.Single().ItineraryId);
        Assert.AreEqual("60121", disabled.Caps.Single());

        await SetNotificationsAsync(newSession, true);
        var last = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Ultima visita");
        var enabled = await GetAsync<OperatorInbox>(economicOperator, Inbox);
        Assert.IsTrue(enabled.NotificationsEnabled);
        CollectionAssert.AreEqual(new[] { last, first }, enabled.Notifications.Select(item => item.ItineraryId).ToArray());
    }

    /// <summary>
    /// Sends an empty settings body while the preference is disabled and checks that it stays disabled.
    /// </summary>
    [TestMethod]
    public async Task AnEmptyPreferenceUpdateDoesNotChangeTheSavedSetting()
    {
        var economicOperator = await LoginAsync("economicoperator");
        await SetNotificationsAsync(economicOperator, false);
        await ExpectAsync(economicOperator, HttpMethod.Put, Inbox + "/settings", HttpStatusCode.BadRequest, new { });
        Assert.IsFalse((await GetAsync<OperatorInbox>(economicOperator, Inbox)).NotificationsEnabled);
    }

    /// <summary>
    /// Opens, closes, and reopens a confirmed route to check message counts, read status, and the current
    /// participation flag in old messages.
    /// </summary>
    [TestMethod]
    public async Task OpeningAndReopeningCreateOneNoticePerTransition()
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        await AddCapAsync(economicOperator, "60121");
        var id = await CreateItineraryAsync(editor, await CreateStopsAsync(editor), publish: true);
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);

        await SetParticipationAsync(editor, id, true);
        await SetParticipationAsync(editor, id, true);
        var firstNotice = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.IsTrue(firstNotice.Open);
        await ExpectAsync(economicOperator, HttpMethod.Put, $"{Inbox}/{firstNotice.Id}/read", HttpStatusCode.NoContent);

        await SetParticipationAsync(editor, id, false);
        var closed = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.IsFalse(closed.Open);
        Assert.IsTrue(closed.Read);

        await SetParticipationAsync(editor, id, true);
        var reopened = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications;
        Assert.HasCount(2, reopened);
        Assert.AreEqual(firstNotice.Id, reopened[1].Id);
        Assert.AreNotEqual(firstNotice.Id, reopened[0].Id);
        Assert.AreEqual(id, reopened[0].ItineraryId);
        Assert.IsFalse(reopened[0].Read);
        Assert.IsTrue(reopened.All(notice => notice.Open));
    }

    /// <summary>
    /// Adds a matching stop to a revision and checks that the notice appears on republication with the new
    /// route metadata.
    /// </summary>
    [TestMethod]
    public async Task ARevisedRouteNotifiesAgainstItsNewStopsWhenRepublished()
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        await AddCapAsync(economicOperator, "00144");
        var stops = await CreateStopsAsync(editor, "60121", "60122", "00144");
        var id = await CreateItineraryAsync(editor, stops[..2], open: true, publish: true);
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);

        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.NoContent,
            new RevisePublishedItinerary(Selection(stops), new ParticipationInput(true),
                Editorial with { Title = "Nuovo tratto" }));
        Assert.HasCount(0, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications);
        await PublishAsync(editor, id);

        var notice = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.AreEqual(id, notice.ItineraryId);
        Assert.AreEqual("Nuovo tratto", notice.ItineraryTitle);
        Assert.AreEqual("00144", notice.MatchingCaps.Single());
        Assert.IsTrue(notice.Open);
    }

    /// <summary>
    /// Seeds another eligible recipient and checks that messages are isolated and their first read time
    /// survives retries.
    /// </summary>
    [TestMethod]
    public async Task EachEligibleOperatorReceivesItsOwnNoticeAndCanOnlyReadItsOwn()
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        await AddCapAsync(economicOperator, "60121");
        var peer = await InsertOtherOperatorAsync();
        await ExecuteAsync("INSERT INTO fyi.economic_operator_cap (operator_id, cap) VALUES (@peer, 60122)", ("peer", peer));
        var id = await CreateItineraryAsync(editor, await CreateStopsAsync(editor), open: true, publish: true);

        var myNotice = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single();
        Assert.AreEqual("60121", myNotice.MatchingCaps.Single());
        var peerNotice = await ScalarAsync<Guid>("""
            SELECT id FROM fyi.itinerary_notification
            WHERE itinerary_id = @itinerary AND operator_id = @peer AND matching_caps = ARRAY[60122]
            """, ("itinerary", id), ("peer", peer));
        await ExpectAsync(economicOperator, HttpMethod.Put, $"{Inbox}/{peerNotice}/read", HttpStatusCode.NotFound);
        await ExpectAsync(economicOperator, HttpMethod.Put, $"{Inbox}/{Guid.NewGuid()}/read", HttpStatusCode.NotFound);
        await ExpectAsync(economicOperator, HttpMethod.Put, $"{Inbox}/{myNotice.Id}/read", HttpStatusCode.NoContent);

        var timestamp = await ScalarAsync<DateTime>("SELECT read_at FROM fyi.itinerary_notification WHERE id = @id",
            ("id", myNotice.Id));
        await ExpectAsync(economicOperator, HttpMethod.Put, $"{Inbox}/{myNotice.Id}/read", HttpStatusCode.NoContent);
        Assert.AreEqual(timestamp, await ScalarAsync<DateTime>(
            "SELECT read_at FROM fyi.itinerary_notification WHERE id = @id", ("id", myNotice.Id)));
        Assert.IsTrue(await ScalarAsync<bool>("SELECT read_at IS NULL FROM fyi.itinerary_notification WHERE id = @id",
            ("id", peerNotice)));
        await RemoveCapAsync(economicOperator, "60122");
        Assert.AreEqual(1L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_operator_cap WHERE operator_id = @id",
            ("id", peer)));
    }

    /// <summary>
    /// Interleaves route openings and a rejection to verify that timestamp order spans both inbox message
    /// types.
    /// </summary>
    [TestMethod]
    public async Task OpeningAndModerationMessagesShareOneChronologicalInbox()
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        await AddCapAsync(economicOperator, "60121");
        var stops = await CreateStopsAsync(editor);
        var first = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Prima visita");
        var proposal = await SubmitAsync(economicOperator, Experience(first, stops[0], stops[1]));
        await ReviewAsync(editor, first, proposal, approve: false, reason: "Non pertinente");
        var last = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Ultima visita");

        var notifications = (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications;
        CollectionAssert.AreEqual(new[] { last, first, first }, notifications.Select(item => item.ItineraryId).ToArray());
        CollectionAssert.AreEqual(new[] { null, "Non pertinente", null },
            notifications.Select(item => item.RejectionReason).ToArray());
        CollectionAssert.AreEqual(notifications.Select(item => item.CreatedAt).OrderDescending().ToArray(),
            notifications.Select(item => item.CreatedAt).ToArray());
    }

    /// <summary>
    /// Sends competing requests to open a route and verifies that PostgreSQL records a single opening
    /// notification.
    /// </summary>
    [TestMethod]
    public async Task ConcurrentOpenRequestsGenerateOnlyOneOpportunityNotice()
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        await AddCapAsync(economicOperator, "60121");
        var id = await CreateItineraryAsync(editor, await CreateStopsAsync(editor), publish: true);

        await Task.WhenAll(SetParticipationAsync(editor, id, true), SetParticipationAsync(editor, id, true));

        Assert.AreEqual(id, (await GetAsync<OperatorInbox>(economicOperator, Inbox)).Notifications.Single().ItineraryId);
    }

    private static Task AddCapAsync(HttpClient client, string cap) =>
        ExpectAsync(client, HttpMethod.Put, $"{ActivityCaps}/{cap}", HttpStatusCode.NoContent);

    private static Task RemoveCapAsync(HttpClient client, string cap) =>
        ExpectAsync(client, HttpMethod.Delete, $"{ActivityCaps}/{cap}", HttpStatusCode.NoContent);

    private static Task SetNotificationsAsync(HttpClient client, bool enabled) =>
        ExpectAsync(client, HttpMethod.Put, Inbox + "/settings", HttpStatusCode.NoContent, new NotificationSettingsInput(enabled));
}
