using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>US12. All dates belong to the anonymous POST, even when the selection is also shared.</summary>
[TestClass]
public sealed class PlannedVisitTests : ApiTest
{
    private static string Path(Guid route) => $"{Public}/{route}/summary";
    private static string Monday
    {
        get
        {
            var today = DateTime.UtcNow.Date;
            return today.AddDays(22 - (int)today.DayOfWeek).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private async Task<(Guid Route, Guid Id, HttpClient Owner)> ScheduledAsync(bool closed = false)
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var id = await SubmitAsync(owner, Experience(route, stops[0], stops[1]) with
        {
            CancellationDeadlineHours = 12,
            Availability = closed ? [] : [new(1, "10:00", "12:00"), new(1, "14:00", "18:00")]
        });
        await ReviewAsync(editor, route, id);
        return (route, id, owner);
    }

    private static CreateSharedRoute Choose(Guid id, string? time) =>
        new([id], PlannedVisits: [new(id, time)]);

    [TestMethod]
    public async Task EditAndClearRecalculateFromCurrentHoursWithoutRecordingAnything()
    {
        var (route, id, owner) = await ScheduledAsync();
        var tourist = NewClient();
        var path = Path(route);
        var date = Monday;
        using var response = await RequestAsync(tourist, HttpMethod.Post, path, Choose(id, date + "T10:00"));
        await AssertStatusAsync(response, HttpStatusCode.OK);
        Assert.IsTrue(response.Headers.CacheControl?.NoStore);
        Assert.IsFalse(response.Headers.Contains("Set-Cookie"));
        var summary = (await response.Content.ReadFromJsonAsync<VisitSelection>())!;
        var first = summary.PlannedVisits.Single();
        Assert.AreEqual(id, first.ExperienceId);
        Assert.AreEqual(10, first.PlannedAt!.Value.Hour);
        Assert.AreEqual(first.PlannedAt.Value.AddHours(-12), first.CancellationExpiry);
        Assert.AreEqual("Cancellation still possible", first.CancellationStatus);
        Assert.IsTrue(summary.EvaluatedAt < first.CancellationExpiry);
        var edited = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, path, Choose(id, date + "T15:30"));
        Assert.AreEqual(first.CancellationExpiry!.Value.AddMinutes(330), edited.PlannedVisits.Single().CancellationExpiry);
        await ExpectAsync(owner, HttpMethod.Put, $"{Proposals}/mine/{id}/cancellation-deadline",
            HttpStatusCode.NoContent, new { cancellationDeadlineHours = 0 });
        var updated = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, path, Choose(id, date + "T10:00"));
        Assert.AreEqual(first.PlannedAt, updated.PlannedVisits.Single().CancellationExpiry);
        foreach (var request in new[] { Choose(id, null), new CreateSharedRoute([id]) })
        {
            var cleared = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, path, request);
            var visit = cleared.PlannedVisits.Single();
            Assert.IsNull(visit.PlannedAt);
            Assert.IsNull(visit.CancellationExpiry);
            Assert.IsNull(visit.CancellationStatus);
            Assert.AreEqual(12.50m, cleared.TotalPrice);
        }
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.shared_route"));
    }

    [TestMethod]
    public async Task InvalidDatesPastInstantsAndTimesOutsideSlotsAreRejected()
    {
        var (route, id, _) = await ScheduledAsync();
        var tourist = NewClient();
        var date = Monday;
        var tuesday = DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)
            .AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var value in new[] { "", date, date + "T24:00", "2030-02-30T10:00", "2030-03-31T02:30",
            DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"), date + "T09:59", date + "T12:00",
            date + "T13:59", date + "T18:00", tuesday + "T10:30" })
        {
            var problem = await SendAsync<JsonElement>(tourist, HttpMethod.Post, Path(route),
                Choose(id, value), HttpStatusCode.BadRequest);
            HasError(problem, "plannedVisits[0].plannedAt");
        }
    }

    [TestMethod]
    public async Task AClosedWeekAllowsSelectionButNoDate()
    {
        var (route, closed, _) = await ScheduledAsync(true);
        var tourist = NewClient();
        await ExpectAsync(tourist, HttpMethod.Post, Path(route), HttpStatusCode.BadRequest, Choose(closed, Monday + "T10:00"));
        await ExpectAsync(tourist, HttpMethod.Post, Path(route), HttpStatusCode.OK, new CreateSharedRoute([closed]));
    }

    [TestMethod]
    public async Task RejectsDuplicateUnselectedAndMalformedPlans()
    {
        var (route, id, _) = await ScheduledAsync();
        var tourist = NewClient();
        var time = Monday + "T10:00";
        foreach (var input in new object[]
        {
            new CreateSharedRoute([id], PlannedVisits: [new(id, time), new(id, time)]),
            new CreateSharedRoute([id], PlannedVisits: [null]),
            new CreateSharedRoute([id], PlannedVisits: [new(Guid.NewGuid(), time)]),
            new CreateSharedRoute([], PlannedVisits: [new(id, time)]),
            new { experienceIds = new[] { id }, plannedVisits = new[] { new { experienceId = id } } },
            new { experienceIds = new[] { id }, plannedVisits = new[] { new { experienceId = id, plannedAt = 3 } } }
        })
            await ExpectAsync(tourist, HttpMethod.Post, Path(route), HttpStatusCode.BadRequest, input);
    }

    [TestMethod]
    public async Task AnExplicitOffsetIsAnInstantAndUnscheduledExperiencesStillRejectPastTimes()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var id = await SubmitAsync(owner, Experience(route, stops[0], stops[1]));
        await ReviewAsync(editor, route, id);
        var tourist = NewClient();
        var date = DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(-7));
        var summary = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, Path(route),
            Choose(id, date.ToString("O")));
        var visit = summary.PlannedVisits.Single();
        Assert.AreEqual(date, visit.PlannedAt);
        Assert.IsNull(visit.CancellationExpiry);
        Assert.AreEqual(PlannedVisit.Possible, visit.CancellationStatus);
        var past = await SendAsync<JsonElement>(tourist, HttpMethod.Post, Path(route),
            Choose(id, DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O")), HttpStatusCode.BadRequest);
        Assert.Contains("passato", past.GetProperty("errors").GetProperty("plannedVisits[0].plannedAt")[0].GetString()!);
    }

    [TestMethod]
    public async Task ExpiredTermIsReportedWithoutPreventingDeselectionOrChangingCost()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var id = await SubmitAsync(owner, Experience(route, stops[0], stops[1]) with { CancellationDeadlineHours = 24 });
        await ReviewAsync(editor, route, id);
        var tourist = NewClient();
        var start = DateTime.UtcNow.AddHours(1);
        var summary = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, Path(route), Choose(id, start.ToString("O")));
        var visit = summary.PlannedVisits.Single();
        Assert.AreEqual(start, visit.PlannedAt!.Value.UtcDateTime);
        Assert.AreEqual(start.AddHours(-24), visit.CancellationExpiry!.Value.UtcDateTime);
        Assert.AreEqual("Cancellation deadline expired", visit.CancellationStatus);
        Assert.AreEqual(12.50m, summary.TotalPrice);
        var deselected = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, Path(route), new CreateSharedRoute([]));
        Assert.HasCount(0, deselected.PlannedVisits);
        Assert.AreEqual(0m, deselected.TotalPrice);
    }

    [TestMethod]
    public async Task PackageMembersHaveIndependentTimesAndUseTheirOwnApprovedSlots()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var input = Experience(route, stops[0], stops[1]);
        var first = await SubmitAsync(owner, input with { Availability = [new(1, "10:00", "11:00")], CancellationDeadlineHours = 2 });
        var second = await SubmitAsync(owner, input with { Name = "Giardino" });
        var third = await SubmitAsync(owner, input with { Name = "Mostra", CancellationDeadlineHours = 0 });
        foreach (var id in new[] { first, second, third }) await ReviewAsync(editor, route, id);
        var package = await SendAsync<JsonElement>(owner, HttpMethod.Post, "/api/packages",
            new { name = "Museo e giardino", price = 18, experienceIds = new[] { first, second } }, HttpStatusCode.Created);
        var offer = package.GetProperty("id").GetGuid();
        await ExpectAsync(editor, HttpMethod.Put, $"/api/packages/itinerary/{route}/{offer}",
            HttpStatusCode.NoContent, new { approve = true, revision = 1 });
        var date = Monday;
        var request = new CreateSharedRoute([third], [offer], PlannedVisits:
            [new(second, date + "T12:30"), new(first, date + "T10:00"), new(third, date + "T15:00")]);
        var tourist = NewClient();
        var result = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, Path(route), request);
        var visits = result.PlannedVisits.ToDictionary(visit => visit.ExperienceId);
        Assert.HasCount(3, visits);
        Assert.AreEqual(8, visits[first].CancellationExpiry!.Value.Hour);
        Assert.AreEqual(12, visits[second].PlannedAt!.Value.Hour);
        Assert.IsNull(visits[second].CancellationExpiry);
        Assert.AreEqual("Cancellation still possible", visits[second].CancellationStatus);
        Assert.AreEqual(visits[third].PlannedAt, visits[third].CancellationExpiry);
        Assert.AreEqual(30.50m, result.TotalPrice);
        await ExpectAsync(tourist, HttpMethod.Post, Path(route), HttpStatusCode.BadRequest,
            request with { PlannedVisits = [new(first, date + "T12:30")] });
        await ExpectAsync(tourist, HttpMethod.Post, Path(route), HttpStatusCode.BadRequest,
            request with { PlannedVisits = [new(offer, date + "T10:00")] });
    }

    [TestMethod]
    public async Task AShareAndAnotherPreviewCannotRecoverPersonalDates()
    {
        var (route, id, _) = await ScheduledAsync();
        var request = Choose(id, Monday + "T10:00");
        var tourist = NewClient();
        await ExpectAsync(tourist, HttpMethod.Post, Path(route), HttpStatusCode.OK, request);
        var link = await SendAsync<RouteReference>(tourist, HttpMethod.Post, $"{Public}/{route}/shares",
            request, HttpStatusCode.Created);
        var shared = await GetAsync<JsonElement>(NewClient(), $"{Itineraries}/shared/{link.Reference}");
        Assert.DoesNotContain("plannedAt", shared.GetRawText());
        Assert.DoesNotContain("cancellationExpiry", shared.GetRawText());
        var fresh = await SendAsync<VisitSelection>(NewClient(), HttpMethod.Post, Path(route), new CreateSharedRoute([id]));
        Assert.IsNull(fresh.PlannedVisits.Single().PlannedAt);
        Assert.AreEqual(1L, await ScalarAsync<long>("SELECT count(*) FROM fyi.shared_route"));
    }
}
