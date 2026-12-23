using System.Net;
using FYI.Controllers;

namespace FYI.IntegrationTests;

/// <summary>Persists editor attribution and timestamps for actual participation transitions.</summary>
[TestClass]
public sealed class ItineraryParticipationHistoryTests : ApiTest
{
    [TestMethod]
    public async Task ParticipationChangesRecordEditorAndTimestampButIgnoreNoOps()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, publish: true);
        var startedAt = DateTime.UtcNow;

        await SetParticipationAsync(editor, id, true);
        await SetParticipationAsync(editor, id, true);
        await SetParticipationAsync(editor, id, false);

        var previousStates = await ScalarAsync<bool[]>("""
            SELECT array_agg(previous_accepts_economic_stops ORDER BY id)
            FROM fyi.itinerary_participation_history WHERE itinerary_id = @id
            """, ("id", id));
        var states = await ScalarAsync<bool[]>("""
            SELECT array_agg(accepts_economic_stops ORDER BY id)
            FROM fyi.itinerary_participation_history WHERE itinerary_id = @id
            """, ("id", id));
        CollectionAssert.AreEqual(new[] { false, true }, previousStates);
        CollectionAssert.AreEqual(new[] { true, false }, states);

        var owner = await ScalarAsync<Guid>("SELECT created_by FROM fyi.itinerary WHERE id = @id", ("id", id));
        var editors = await ScalarAsync<Guid[]>("""
            SELECT array_agg(editor_id ORDER BY id)
            FROM fyi.itinerary_participation_history WHERE itinerary_id = @id
            """, ("id", id));
        CollectionAssert.AreEqual(new[] { owner, owner }, editors);
        var timestamps = await ScalarAsync<DateTime[]>("""
            SELECT array_agg(changed_at ORDER BY id)
            FROM fyi.itinerary_participation_history WHERE itinerary_id = @id
            """, ("id", id));
        Assert.HasCount(2, timestamps);
        Assert.IsTrue(timestamps.All(timestamp => timestamp >= startedAt && timestamp <= DateTime.UtcNow));
        Assert.IsTrue(timestamps[0] <= timestamps[1]);
    }

    [TestMethod]
    public async Task RevisionAndWithdrawalRecordAutomaticParticipationClosures()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops, open: true, publish: true);

        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}/revision", HttpStatusCode.NoContent,
            new RevisePublishedItinerary(Selection(stops.Reverse().ToArray())));
        await PublishAsync(editor, id);
        await SetParticipationAsync(editor, id, true);
        await WithdrawItineraryAsync(editor, id);

        var states = await ScalarAsync<bool[]>("""
            SELECT array_agg(accepts_economic_stops ORDER BY id)
            FROM fyi.itinerary_participation_history WHERE itinerary_id = @id
            """, ("id", id));
        CollectionAssert.AreEqual(new[] { false, true, false }, states);

        var owner = await ScalarAsync<Guid>("SELECT created_by FROM fyi.itinerary WHERE id = @id", ("id", id));
        var editors = await ScalarAsync<Guid[]>("""
            SELECT array_agg(editor_id ORDER BY id)
            FROM fyi.itinerary_participation_history WHERE itinerary_id = @id
            """, ("id", id));
        CollectionAssert.AreEqual(new[] { owner, owner, owner }, editors);
    }
}
