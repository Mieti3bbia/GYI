using FYI.Application;
using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Mvc;
using static tests.WebFixture;

namespace tests.Controllers;

/// <summary>
/// Editor write contracts for itinerary actions, including validation, actor scope, and HTTP result mapping.
/// </summary>
[TestClass]
public sealed class ItinerariesControllerTests
{
    private static readonly ItineraryFields Fields = new("Borghi", ItineraryTheme.Artistico, "Una visita", "Marche");
    private static DraftStopChange[] Legs => [new(Departure, null), new(Arrival, null)];
    private static CreateDraft Draft => new(Fields.Title, Fields.Theme, Fields.Description,
        Fields.GeographicArea, [Departure, Arrival], null);

    private static ItinerariesController Controller(IItineraryStore store, IEconomicStopStore proposals)
    {
        var ctx = Context(SecurityManager.EditorRole, Actor.ToString());
        return Attach(new ItinerariesController(store, proposals, CreateSecurityManager(ctx)), ctx);
    }

    /// <summary>
    /// Checks that missing or unusable editorial text is reported under the original request field before any
    /// store call.
    /// </summary>
    [TestMethod]
    [DataRow("title")]
    [DataRow("theme")]
    [DataRow("description")]
    [DataRow("geographicArea")]
    public async Task DraftRequiresEveryEditorialField(string field)
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var input = field switch
        {
            "title" => Draft with { Title = null },
            "theme" => Draft with { Theme = null },
            "description" => Draft with { Description = "x\0y" },
            _ => Draft with { GeographicArea = "" }
        };
        Validation((await Controller(store.Object, proposals.Object).Create(input, default)).Result, field);
    }

    /// <summary>Keep every form error, including the path of a nested field, in one response.</summary>
    [TestMethod]
    public async Task InvalidMetadataAndInlineStopsReportAllFieldsWithoutWriting()
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var stop = StopsControllerTests.Valid with { Name = " ", Latitude = -91, CoverImageUrl = "ftp://host/file" };
        var input = new UpdateDraft("", (ItineraryTheme)99, "Test", "Marche", [null, new(null, stop)]);
        var result = await Controller(store.Object, proposals.Object).Update(Route, input, default);
        Validation(result, "title", "theme", "stops[0]", "stops[1].name", "stops[1].latitude", "stops[1].coverImageUrl");
    }

    /// <summary>
    /// Exercises both creation and stop replacement with empty and one-stop selections.
    /// </summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public async Task DraftAndStopReplacementRequireAtLeastTwoStops(int count)
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var ids = new[] { Departure }.Take(count).ToArray();
        Validation((await Controller(store.Object, proposals.Object).Create(Draft with { StopIds = ids }, default)).Result, "stopIds");
        Validation(await Controller(store.Object, proposals.Object).UpdateStops(Route, new(ids), default), "stopIds");
    }

    /// <summary>
    /// Checks that submitting both representations of the stop sequence fails before persistence.
    /// </summary>
    [TestMethod]
    public async Task RejectsAmbiguousStopInput()
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Validation((await Controller(store.Object, proposals.Object).Create(Draft with { Stops = Legs }, default)).Result, "stops");
    }

    /// <summary>
    /// Uses multiple invalid inline stops to verify the nested validation keys and array indices.
    /// </summary>
    [TestMethod]
    public async Task LabelsErrorsWithTheIndexOfTheInvalidStop()
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var input = Draft with { StopIds = null, Stops = [null, new(null, StopsControllerTests.Valid with { Longitude = 181 })] };
        Validation((await Controller(store.Object, proposals.Object).Create(input, default)).Result, "stops[0]", "stops[1].longitude");
    }

    /// <summary>
    /// Checks that the pending creation result contains a detail location and that the ordered selection and
    /// optional participation reach the store.
    /// </summary>
    [TestMethod]
    [DataRow(null, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public async Task DraftCreationKeepsTheRequestedOrderAndParticipation(bool? open, bool expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.CreateItineraryAsync),
            Task.FromResult((ItineraryWriteResult.Saved, Route)), Actor, Fields, Legs, expected, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var result = (await Controller(store.Object, proposals.Object)
            .Create(Draft with { Participation = open.HasValue ? new(open) : null }, default)).Result;
        Status(result, 201);
        var created = (CreatedAtActionResult)result!;
        Assert.AreEqual(nameof(ItinerariesController.Detail), created.ActionName);
        Assert.AreEqual(Route, created.RouteValues!["id"]);
        Assert.AreEqual(new ItinerarySummary(Route, Fields.Title, ItineraryStatus.Pending), created.Value);
    }

    /// <summary>Forwards the source and the edited form, then returns the location of the new pending itinerary.</summary>
    [TestMethod]
    public async Task DuplicatingReturnsANewDraftLocation()
    {
        var newId = Guid.NewGuid();
        var fields = Fields with { Title = "Borghi (copia)", Theme = ItineraryTheme.Storico };
        DraftStopChange[] stops = [new(Arrival, null), new(Departure, StopsControllerTests.Valid)];
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.DuplicateItineraryAsync),
            Task.FromResult((ItineraryWriteResult.Saved, newId)), Actor, Route, fields, stops, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var input = new CreateDraft(fields.Title, fields.Theme, fields.Description, fields.GeographicArea,
            null, stops, new(true), Route);

        var result = (await Controller(store.Object, proposals.Object).Create(input, default)).Result;

        Status(result, 201);
        var created = (CreatedAtActionResult)result!;
        Assert.AreEqual(nameof(ItinerariesController.Detail), created.ActionName);
        Assert.AreEqual(newId, created.RouteValues!["id"]);
        Assert.AreEqual(new ItinerarySummary(newId, fields.Title, ItineraryStatus.Pending), created.Value);
    }

    /// <summary>Reports a missing or inaccessible source without falling back to ordinary draft creation.</summary>
    [TestMethod]
    public async Task DuplicatingAnUnavailableItineraryExplainsTheFailure()
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.DuplicateItineraryAsync),
            Task.FromResult((ItineraryWriteResult.NotFound, Guid.Empty)), Actor, Route, Fields, Legs, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();

        var result = (await Controller(store.Object, proposals.Object)
            .Create(Draft with { SourceItineraryId = Route }, default)).Result;

        Status(result, 404);
        var problem = (ProblemDetails)((ObjectResult)result!).Value!;
        Assert.AreEqual("L’itinerario originale non esiste più o non è accessibile.", problem.Detail);
    }

    /// <summary>Applies the minimum stop count to the editor's modified copy before saving anything.</summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public async Task DuplicatingRequiresAtLeastTwoStops(int count)
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var input = Draft with { SourceItineraryId = Route, StopIds = Draft.StopIds![..count] };

        Validation((await Controller(store.Object, proposals.Object).Create(input, default)).Result, "stopIds");
    }

    /// <summary>
    /// Maps duplicate itineraries to conflict and unavailable, repeated, or insufficient stops to selection
    /// validation errors.
    /// </summary>
    [TestMethod]
    [DataRow(ItineraryWriteResult.DuplicateItinerary, 409)]
    [DataRow(ItineraryWriteResult.DuplicateStops, 400)]
    [DataRow(ItineraryWriteResult.UnavailableStops, 400)]
    [DataRow(ItineraryWriteResult.IncompleteItinerary, 400)]
    public async Task DraftConflictsMapToThePublicStatus(ItineraryWriteResult outcome, int expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.CreateItineraryAsync),
            Task.FromResult((outcome, Guid.Empty)), Actor, Fields, Legs, false, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var result = (await Controller(store.Object, proposals.Object).Create(Draft, default)).Result;
        if (expected == 400)
        {
            Validation(result, "stopIds");
            return;
        }

        Status(result, expected);
        var problem = (ProblemDetails)((ObjectResult)result!).Value!;
        Assert.AreEqual("Esiste già un itinerario con lo stesso titolo e le stesse tappe nello stesso ordine.", problem.Detail);
    }

    /// <summary>
    /// Checks that an update forwards the acting editor, revised text, new inline stop details, and
    /// participation together.
    /// </summary>
    [TestMethod]
    [DataRow(ItineraryWriteResult.Saved, 204)]
    [DataRow(ItineraryWriteResult.NotFound, 404)]
    [DataRow(ItineraryWriteResult.DuplicateItinerary, 409)]
    public async Task UpdateForwardsFieldsAndNewStopDetails(ItineraryWriteResult outcome, int expected)
    {
        DraftStopChange[] stops = [new(Arrival, null), new(null, StopsControllerTests.Valid)];
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.UpdatePrivateAsync),
            Task.FromResult(outcome), Actor, Route, ItineraryStatus.Pending, stops, Fields, true, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var input = new UpdateDraft(Fields.Title, Fields.Theme, Fields.Description, Fields.GeographicArea, stops, new(true));
        Status(await Controller(store.Object, proposals.Object).Update(Route, input, default), expected);
    }

    /// <summary>
    /// Checks that a stop-only update forwards the new visit order with both optional metadata arguments
    /// unset.
    /// </summary>
    [TestMethod]
    [DataRow(ItineraryWriteResult.Saved, 204)]
    [DataRow(ItineraryWriteResult.DuplicateStops, 400)]
    [DataRow(ItineraryWriteResult.DuplicateItinerary, 409)]
    public async Task StopReplacementDoesNotSendItineraryFields(ItineraryWriteResult outcome, int expected)
    {
        DraftStopChange[] reversed = [new(Arrival, null), new(Departure, null)];
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.UpdatePrivateAsync),
            Task.FromResult(outcome), Actor, Route, ItineraryStatus.Pending, reversed, null, null, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Status(await Controller(store.Object, proposals.Object).UpdateStops(Route, new([Arrival, Departure]), default), expected);
    }

    /// <summary>
    /// Checks that a revision passes the owning actor and replacement payload and maps the store's
    /// publication and validation outcomes.
    /// </summary>
    [TestMethod]
    [DataRow(ItineraryWriteResult.Saved, 204)]
    [DataRow(ItineraryWriteResult.NotFound, 404)]
    [DataRow(ItineraryWriteResult.NotPublished, 409)]
    [DataRow(ItineraryWriteResult.InvalidRevision, 400)]
    [DataRow(ItineraryWriteResult.DuplicateItinerary, 409)]
    public async Task PublishedRevisionForwardsTheEditorAndRevisedRoute(ItineraryWriteResult outcome, int expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.ProposeRevisionAsync),
            Task.FromResult(outcome), Actor, Route, Legs, Fields, false, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Status(await Controller(store.Object, proposals.Object).ProposeRevision(Route, new(Legs, new(false), Fields), default), expected);
    }

    /// <summary>
    /// Checks that an invalid revision can report both stop selection and proposed metadata errors at once.
    /// </summary>
    [TestMethod]
    public async Task PublishedRevisionValidatesNewFieldsAndRoute()
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Validation(await Controller(store.Object, proposals.Object)
            .ProposeRevision(Route, new([new(null, null)], Fields: Fields with { Title = "" }), default),
            "stopIds", "stops[0]", "title");
    }

    /// <summary>
    /// Checks publication response mapping for success, missing ownership or itinerary, and persistently
    /// invalid or duplicate drafts.
    /// </summary>
    [TestMethod]
    [DataRow(ItineraryWriteResult.Saved, 204)]
    [DataRow(ItineraryWriteResult.NotFound, 404)]
    [DataRow(ItineraryWriteResult.IncompleteItinerary, 409)]
    [DataRow(ItineraryWriteResult.UnavailableStops, 409)]
    [DataRow(ItineraryWriteResult.DuplicateItinerary, 409)]
    public async Task ConfirmMapsPersistenceOutcomes(ItineraryWriteResult outcome, int expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.ConfirmItineraryAsync),
            Task.FromResult(outcome), Actor, Route, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Status(await Controller(store.Object, proposals.Object).Confirm(Route, default), expected);
    }

    [TestMethod]
    [DataRow(ItineraryWriteResult.Saved, 204)]
    [DataRow(ItineraryWriteResult.NotFound, 404)]
    [DataRow(ItineraryWriteResult.NotPublished, 409)]
    public async Task WithdrawUsesTheAuthenticatedOwner(ItineraryWriteResult outcome, int expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.WithdrawItineraryAsync),
            Task.FromResult(outcome), Actor, Route, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Status(await Controller(store.Object, proposals.Object).Withdraw(Route, default), expected);
    }

    [TestMethod]
    [DataRow(ItineraryWriteResult.Saved, 204)]
    [DataRow(ItineraryWriteResult.NotFound, 404)]
    [DataRow(ItineraryWriteResult.NotWithdrawn, 409)]
    [DataRow(ItineraryWriteResult.IncompleteItinerary, 409)]
    [DataRow(ItineraryWriteResult.UnavailableStops, 409)]
    [DataRow(ItineraryWriteResult.DuplicateItinerary, 409)]
    public async Task RepublishMapsStateAndPublicationConflicts(ItineraryWriteResult outcome, int expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.RepublishItineraryAsync),
            Task.FromResult(outcome), Actor, Route, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Status(await Controller(store.Object, proposals.Object).Republish(Route, default), expected);
    }

    /// <summary>
    /// Checks that a dependency conflict is distinguishable from a missing itinerary during deletion.
    /// </summary>
    [TestMethod]
    [DataRow(ItineraryWriteResult.Saved, 204)]
    [DataRow(ItineraryWriteResult.NotFound, 404)]
    [DataRow(ItineraryWriteResult.HasDependencies, 409)]
    public async Task DeleteMapsPersistenceOutcomes(ItineraryWriteResult outcome, int expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.DeleteItineraryAsync),
            Task.FromResult(outcome), Actor, Route, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Status(await Controller(store.Object, proposals.Object).Delete(Route, default), expected);
    }

    /// <summary>
    /// Checks both participation values and both persistence outcomes using the authenticated editor ID.
    /// </summary>
    [TestMethod]
    [DataRow(true, true, 204)]
    [DataRow(false, true, 204)]
    [DataRow(true, false, 404)]
    [DataRow(false, false, 404)]
    public async Task ParticipationChangeUsesTheActingEditor(bool open, bool saved, int expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.UpdateParticipationAsync),
            Task.FromResult(saved), Actor, Route, open, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Status(await Controller(store.Object, proposals.Object).UpdateParticipation(Route, new(open), default), expected);
    }

    [TestMethod]
    [DataRow(true, ItineraryWriteResult.Saved, 204)]
    [DataRow(false, ItineraryWriteResult.Saved, 204)]
    [DataRow(true, ItineraryWriteResult.NotFound, 404)]
    public async Task RankingChangeUsesTheActingEditorAndDirectedLeg(bool enabled, ItineraryWriteResult outcome, int expected)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.SetRankingAsync),
            Task.FromResult(outcome), Actor, Route, Departure, Arrival, enabled, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        Status(await Controller(store.Object, proposals.Object)
            .SetRanking(Route, Departure, Arrival, new(enabled), default), expected);
    }
}
