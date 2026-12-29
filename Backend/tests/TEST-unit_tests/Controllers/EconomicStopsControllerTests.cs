using FYI.Application;
using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using System.Reflection;
using static tests.WebFixture;

namespace tests.Controllers;

/// <summary>
/// Controller-level contracts for economic proposals, moderation, and the operator inbox with a strict store
/// double.
/// </summary>
[TestClass]
public sealed class EconomicStopsControllerTests
{
    private static ProposeEconomicStop Input => new(Route, Departure, Arrival, "  Museo ", " Visita  ", 43m, 13m, 7m);
    private static EconomicStopInput Payload => new(Route, Departure, Arrival, "Museo", "Visita", 43m, 13m, 7m, PricingType.Paid);
    private static readonly EconomicStopVariant Variant = new(Proposal, Departure, Arrival, "Museo", "Visita", 43m, 13m, 7m, PricingType.Paid);

    private static EconomicStopsController Controller(IEconomicStopStore store, bool editor = false, string method = "POST")
    {
        var ctx = Context(editor ? SecurityManager.EditorRole : SecurityManager.OperatorRole, Actor.ToString());
        ctx.Request.Method = method;
        return Attach(new EconomicStopsController(CreateSecurityManager(ctx), store), ctx);
    }

    [TestMethod]
    [DataRow(0, true, 204)]
    [DataRow(24, false, 404)]
    [DataRow(null, true, 204)]
    public async Task CancellationUsesOnlyTheAuthenticatedOperatorAndTheRequestedProposal(int? hours, bool saved, int status)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.SetCancellationDeadlineAsync),
            Task.FromResult(saved), Actor, Proposal, hours, CancellationToken.None);
        var result = await Controller(store.Object, method: "PUT").SetCancellationDeadline(Proposal,
            new() { CancellationDeadlineHours = hours }, default);
        Status(result, status);
    }

    [TestMethod]
    public async Task MissingOrNegativeCancellationTermsCannotReachTheStore()
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        const string field = "cancellationDeadlineHours";
        Validation(await Controller(store.Object).Submit(Input with { CancellationDeadlineHours = -1 }, default), field);
        Validation(await Controller(store.Object).SetCancellationDeadline(Proposal, new(), default), field);
        Validation(await Controller(store.Object).SetCancellationDeadline(Proposal,
            new() { CancellationDeadlineHours = -1 }, default), field);
    }

    [TestMethod]
    [DataRow(ProposalWriteResult.Saved, 201)]
    [DataRow(ProposalWriteResult.NotFound, 404)]
    [DataRow(ProposalWriteResult.Closed, 409)]
    [DataRow(ProposalWriteResult.InvalidSegment, 400)]
    [DataRow(ProposalWriteResult.SameSegment, 409)]
    public async Task CopyPassesTheActorAndDestinationAndReportsOutcomes(ProposalWriteResult result, int status)
    {
        Action<object?> verifyCopy = callback =>
        {
            var prepare = (Func<EconomicStopVariant, EconomicStopInput?>)callback!;
            var source = Variant with { DepartureStopId = Arrival, ArrivalStopId = Departure };
            Assert.AreEqual(Payload, prepare(source));
        };
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.CopyAsync),
            Task.FromResult((result, result == ProposalWriteResult.Saved ? (Guid?)Proposal : null)),
            Actor, Proposal, Route, verifyCopy, CancellationToken.None);
        var response = await Controller(store.Object).Copy(Proposal, new(Route, Departure, Arrival), default);
        if (result == ProposalWriteResult.InvalidSegment) Validation(response, "segment");
        else Status(response, status);
        if (result == ProposalWriteResult.SameSegment)
            StringAssert.Contains(((ProblemDetails)((ObjectResult)response).Value!).Detail!, "segmento");
    }

    [TestMethod]
    public async Task CopyRejectsMissingDestinationWithoutCallingStore()
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        Validation(await Controller(store.Object).Copy(Proposal, new(Guid.Empty, Guid.Empty, Guid.Empty), default),
            "itineraryId", "segment");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CreationAndResubmissionRejectRevisionsAlongsideOtherInvalidFields(bool resubmit)
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        var controller = Controller(store.Object);
        var invalid = Input with { Revision = 2, Price = -1, Latitude = null, ArrivalStopId = Departure };
        var response = resubmit
            ? await controller.Resubmit(Proposal, invalid, default)
            : await controller.Submit(invalid, default);
        Validation(response, "revision", "price", "latitude", "segment");
    }

    /// <summary>
    /// Isolates one invalid field per request and checks that segment endpoint errors share the segment
    /// validation key.
    /// </summary>
    [TestMethod]
    [DataRow("name")]
    [DataRow("description")]
    [DataRow("latitude")]
    [DataRow("longitude")]
    [DataRow("itineraryId")]
    [DataRow("departure")]
    [DataRow("arrival")]
    [DataRow("identical")]
    public async Task SubmissionRejectsInvalidProposalFields(string field)
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        var input = field switch
        {
            "name" => Input with { Name = " " },
            "description" => Input with { Description = "text\0" },
            "latitude" => Input with { Latitude = 90.01m },
            "longitude" => Input with { Longitude = -180.01m },
            "itineraryId" => Input with { ItineraryId = Guid.Empty },
            "departure" => Input with { DepartureStopId = Guid.Empty },
            "arrival" => Input with { ArrivalStopId = Guid.Empty },
            _ => Input with { ArrivalStopId = Departure }
        };
        Validation(await Controller(store.Object).Submit(input, default),
            field is "departure" or "arrival" or "identical" ? "segment" : field);
    }

    /// <summary>
    /// Checks validation of missing, negative, over-precision, and above-maximum prices before a store call.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("-0.01")]
    [DataRow("1.234")]
    [DataRow("10000000")]
    public async Task RejectsMissingOrOutOfRangePrices(string? price)
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        decimal? amount = price is null ? null : decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture);
        Validation(await Controller(store.Object).Submit(Input with { Price = amount }, default), "price");
    }

    [TestMethod]
    [DataRow("Paid", 0, "price")]
    [DataRow("Free", 10, "price")]
    [DataRow("Other", 10, "pricingType")]
    [DataRow(null, 10, "pricingType")]
    public async Task AnExplicitTariffCannotBeOverriddenByThePrice(string? type, int amount, string field)
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        var input = Input with { PricingType = type, Price = amount };
        Validation(await Controller(store.Object).Submit(input, default), field);
    }

    [TestMethod]
    public async Task AnExplicitlyFreeExperienceCanOmitThePrice()
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.SubmitAsync),
            Task.FromResult((ProposalWriteResult.Saved, (Guid?)Proposal)), Actor,
            Payload with { PricingType = PricingType.Free, Price = 0m }, CancellationToken.None);
        var input = Input with { PricingType = "Free", Price = null };
        Status(await Controller(store.Object).Submit(input, default), 201);
    }

    [TestMethod]
    [DataRow("day")]
    [DataRow("time")]
    [DataRow("overnight")]
    [DataRow("overlap")]
    [DataRow("null")]
    [DataRow("duration")]
    public async Task RejectsInvalidExperienceTiming(string defect)
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        var input = defect switch
        {
            "day" => Input with { Availability = [new(0, "09:00", "10:00")] },
            "time" => Input with { Availability = [new(1, "9:00", "10:00")] },
            "overnight" => Input with { Availability = [new(1, "23:00", "01:00")] },
            "overlap" => Input with { Availability = [new(1, "09:00", "11:00"), new(1, "10:00", "12:00")] },
            "null" => Input with { Availability = [null] },
            _ => Input with { DurationMinutes = 0 }
        };
        Validation(await Controller(store.Object).Submit(input, default),
            defect == "duration" ? "durationMinutes" : "availability");
    }

    [TestMethod]
    public async Task SubmissionNormalizesValidTimingBeforeSaving()
    {
        var store = DispatchProxy.Create<IEconomicStopStore, TimingStore>();
        var capture = (TimingStore)store;
        var input = Input with
        {
            Availability = [new(2, "14:00", "15:00"), new(1, "10:00", "11:00"), new(1, "09:00", "10:00")],
            DurationMinutes = 90
        };
        Status(await Controller(store).Submit(input, default), 201);
        Assert.IsNotNull(capture.Input);
        Assert.AreEqual(90, capture.Input.DurationMinutes);
        CollectionAssert.AreEqual(new[]
        {
            new EconomicStopTimeRange(1, "09:00", "10:00"), new(1, "10:00", "11:00"),
            new(2, "14:00", "15:00")
        }, capture.Input.Availability);
    }

    /// <summary>Captures the normalized time ranges and duration passed to the store during submission.</summary>
    public class TimingStore : DispatchProxy
    {
        public EconomicStopInput? Input { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Assert.AreEqual(nameof(IEconomicStopStore.SubmitAsync), targetMethod?.Name);
            Input = (EconomicStopInput)args![1]!;
            return Task.FromResult((ProposalWriteResult.Saved, (Guid?)Proposal));
        }
    }

    /// <summary>
    /// Checks the normalized store payload and the pending creation response at the inclusive price and
    /// coordinate boundaries.
    /// </summary>
    [TestMethod]
    [DataRow("0", -90, -180)]
    [DataRow("0.01", 0, 0)]
    [DataRow("9999999.99", 90, 180)]
    public async Task SubmissionKeepsExactPricesAndCoordinates(string price, int lat, int lon)
    {
        var amount = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture);
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.SubmitAsync),
            Task.FromResult((ProposalWriteResult.Saved, (Guid?)Proposal)), Actor,
            Payload with { Price = amount, PricingType = amount == 0 ? PricingType.Free : PricingType.Paid,
                Latitude = lat, Longitude = lon }, CancellationToken.None);
        var response = await Controller(store.Object).Submit(Input with { Price = amount, Latitude = lat, Longitude = lon }, default);
        Status(response, 201);
        var body = JsonSerializer.SerializeToElement(((ObjectResult)response).Value);
        Assert.AreEqual("pending", body.GetProperty("status").GetString());
        Assert.AreEqual(Proposal, body.GetProperty("id").GetGuid());
    }

    /// <summary>
    /// Stubs route eligibility outcomes to check the HTTP distinction among closed participation, a missing
    /// route, and an invalid segment.
    /// </summary>
    [TestMethod]
    [DataRow(ProposalWriteResult.Closed, 409)]
    [DataRow(ProposalWriteResult.InvalidSegment, 400)]
    [DataRow(ProposalWriteResult.NotFound, 404)]
    public async Task SubmissionReportsClosedMissingOrInvalidRoutes(ProposalWriteResult outcome, int expected)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.SubmitAsync),
            Task.FromResult((outcome, (Guid?)null)), Actor, Payload, CancellationToken.None);
        var response = await Controller(store.Object).Submit(Input, default);
        if (expected == 400) Validation(response, "segment");
        else Status(response, expected);
    }

    /// <summary>
    /// Checks that a rejection with missing or unusable text cannot reach the review store operation.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  \t")]
    [DataRow("wrong\0text")]
    public async Task RejectionRequiresAValidReason(string? reason)
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        Validation(await Controller(store.Object, editor: true).Review(Route, Proposal, new(false, reason), default), "reason");
    }

    /// <summary>
    /// Checks exact forwarding of the actor, route, proposal, and revision, including the default revision
    /// and trimmed rejection message.
    /// </summary>
    [TestMethod]
    [DataRow(true, null, ProposalWriteResult.Saved, 204)]
    [DataRow(true, 3, ProposalWriteResult.Closed, 409)]
    [DataRow(true, 4, ProposalWriteResult.Changed, 409)]
    [DataRow(false, null, ProposalWriteResult.Saved, 204)]
    [DataRow(false, 3, ProposalWriteResult.Changed, 409)]
    [DataRow(false, 3, ProposalWriteResult.NotFound, 404)]
    public async Task ReviewPassesIdentityVersionDecisionAndTrimmedReason(bool approve, int? revision, ProposalWriteResult outcome, int expected)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.ReviewAsync),
            Task.FromResult(outcome), Actor, Route, Proposal, revision ?? 1, approve,
            approve ? null : "Fuori tema", CancellationToken.None);
        Status(await Controller(store.Object, editor: true)
            .Review(Route, Proposal, new(approve, "  Fuori tema  ", revision), default), expected);
    }

    /// <summary>
    /// Checks that revision and field errors are accumulated in a single validation result.
    /// </summary>
    [TestMethod]
    public async Task RevisionRequiresAVersionAndValidFields()
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        Validation(await Controller(store.Object).Revise(Proposal, Input with { Price = -1 }, default), "revision", "price");
    }

    /// <summary>
    /// Simulates saved, stale, unchanged, and invalid revision outcomes and checks how the controller
    /// expresses them over HTTP.
    /// </summary>
    [TestMethod]
    [DataRow(ProposalWriteResult.Saved, 204)]
    [DataRow(ProposalWriteResult.NotFound, 404)]
    [DataRow(ProposalWriteResult.Changed, 409)]
    [DataRow(ProposalWriteResult.Unchanged, 409)]
    [DataRow(ProposalWriteResult.InvalidSegment, 400)]
    public async Task RevisionForwardsTheVersionAndReportsConflicts(ProposalWriteResult outcome, int expected)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.ReviseAsync),
            Task.FromResult(outcome), Actor, Proposal, 3, Payload, CancellationToken.None);
        Status(await Controller(store.Object).Revise(Proposal, Input with { Revision = 3 }, default), expected);
    }

    /// <summary>
    /// Checks that the requesting user ID accompanies the withdrawal and that an inaccessible proposal maps
    /// to 404.
    /// </summary>
    [TestMethod]
    [DataRow(ProposalWriteResult.Saved, 204)]
    [DataRow(ProposalWriteResult.NotFound, 404)]
    [DataRow(ProposalWriteResult.Changed, 409)]
    public async Task OperatorWithdrawalIsScopedToTheActor(ProposalWriteResult result, int expected)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.WithdrawAsync),
            Task.FromResult(result), Actor, Proposal, CancellationToken.None);
        Status(await Controller(store.Object).Withdraw(Proposal, default), expected);
    }

    /// <summary>
    /// Checks that removing a variant passes the acting editor and both resource IDs to the store.
    /// </summary>
    [TestMethod]
    [DataRow(true, 204)]
    [DataRow(false, 404)]
    public async Task EditorRemovalPassesBothRouteAndProposal(bool found, int expected)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.RemoveAsync),
            Task.FromResult(found), Actor, Route, Proposal, CancellationToken.None);
        Status(await Controller(store.Object, editor: true).Remove(Route, Proposal, default), expected);
    }

    /// <summary>
    /// Checks that the controller returns the store's scoped history as-is and returns 404 for an
    /// inaccessible proposal.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task HistoryReturnsTheOwnerScopedVersions(bool found)
    {
        IReadOnlyList<EconomicStopProposalHistoryEntry>? history = found
            ? [new(Variant, "A", "B", "withdrawn", 2, DateTime.UnixEpoch, null),
               new(Variant with { Price = 3m }, "A", "B", "approved", 1, DateTime.UnixEpoch, null)]
            : null;
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.GetHistoryAsync),
            Task.FromResult(history), Actor, Proposal, CancellationToken.None);
        var result = await Controller(store.Object).History(Proposal, default);
        Status(result, found ? 200 : 404);
        if (found) Assert.AreSame(history, ((OkObjectResult)result).Value);
    }

    /// <summary>
    /// Checks the owner-scoped moderation list and the distinction between absent data and a returned result.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ModerationListsAreScopedToTheOwningEditor(bool found)
    {
        IReadOnlyList<EconomicStopProposal>? proposals = found ?
            [new(Variant, Route, "Borghi", "A", "B", "pending", "Mario", null, 2, DateTime.UnixEpoch)] : null;
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.GetForEditorAsync),
            Task.FromResult(proposals), Actor, Route, CancellationToken.None);
        var response = await Controller(store.Object, editor: true).ForEditor(Route, default);
        Status(response, found ? 200 : 404);
        if (found) Assert.AreSame(proposals, ((OkObjectResult)response).Value);
    }

    /// <summary>
    /// Checks that the controller exposes the eligible opportunities returned by the persistence interface.
    /// </summary>
    [TestMethod]
    public async Task OpenOpportunitiesExposeTheEligibleList()
    {
        IReadOnlyList<OpenItinerary> routes = [new(Route, "Borghi")];
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.GetOpenItinerariesAsync),
            Task.FromResult(routes), CancellationToken.None);
        var response = await Controller(store.Object).Open(default);
        Assert.AreSame(routes, ((OkObjectResult)response).Value);
    }

    [TestMethod]
    public async Task OpportunitySearchUsesTheRequestedCircleWithoutSavingIt()
    {
        IReadOnlyList<Opportunity> routes = [new(Route, "Borghi", [])];
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.FindOpportunitiesAsync),
            Task.FromResult(routes), new ActivityArea(43.1, 13.2, 0.5), CancellationToken.None);
        var response = await Controller(store.Object).Opportunities(new(43.1, 13.2, 0.5), default);
        Assert.AreSame(routes, ((OkObjectResult)response).Value);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task AreaPreferenceIsBoundToCurrentOperator(bool active)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.SetActivityAreaAsync),
            Task.CompletedTask, Actor, active ? new ActivityArea(43.1, 13.2, 10) : null, CancellationToken.None);
        var controller = Controller(store.Object);
        Status(active ? await controller.SaveArea(new(43.1, 13.2, 10), default)
            : await controller.ClearArea(default), 204);
    }

    /// <summary>
    /// Checks that the proposal list uses the request identity and preserves the store's response.
    /// </summary>
    [TestMethod]
    public async Task OperatorListUsesCurrentActor()
    {
        IReadOnlyList<EconomicStopProposal> proposals = [
            new(Variant, Route, "Borghi", "A", "B", "approved", "Mario", null, 2, DateTime.UnixEpoch)
        ];
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.GetByOperatorAsync),
            Task.FromResult(proposals), Actor, CancellationToken.None);
        Assert.AreSame(proposals, ((OkObjectResult)await Controller(store.Object).Mine(default)).Value);
    }

    /// <summary>
    /// Checks that PUT and DELETE produce the respective activation flag and that a zero-padded CAP is parsed
    /// to its numeric value.
    /// </summary>
    [TestMethod]
    [DataRow("PUT", "00144", 144, true)]
    [DataRow("DELETE", "00144", 144, false)]
    [DataRow("PUT", "99999", 99999, true)]
    public async Task CapCommandsKeepTheActorAndOperation(string method, string cap, int number, bool add)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.SetActivityCapAsync),
            Task.CompletedTask, Actor, number, add, CancellationToken.None);
        Status(await Controller(store.Object, method: method).ChangeActivityCap(cap, default), 204);
    }

    /// <summary>
    /// Checks that malformed and non-ASCII CAPs fail validation before storage.
    /// </summary>
    [TestMethod]
    [DataRow("00000")]
    [DataRow("1234")]
    [DataRow("１２３４５")]
    public async Task CapCommandsRejectInvalidCodes(string cap)
    {
        using var store = SingleCall<IEconomicStopStore>.NoCalls();
        Validation(await Controller(store.Object, method: "PUT").ChangeActivityCap(cap, default), "cap");
    }

    /// <summary>
    /// Checks that the controller forwards both values of the preference with the operator ID and handles a
    /// missing account.
    /// </summary>
    [TestMethod]
    [DataRow(true, true, 204)]
    [DataRow(false, true, 204)]
    [DataRow(false, false, 404)]
    public async Task NotificationPreferenceIsSavedForCurrentOperator(bool enabled, bool found, int expected)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.SetNotificationsEnabledAsync),
            Task.FromResult(found), Actor, enabled, CancellationToken.None);
        Status(await Controller(store.Object).UpdateNotificationSettings(new(enabled), default), expected);
    }

    /// <summary>
    /// Checks that a read receipt uses the request identity together with the notification ID.
    /// </summary>
    [TestMethod]
    [DataRow(true, 204)]
    [DataRow(false, 404)]
    public async Task MarkingNotificationReadUsesActorScope(bool found, int expected)
    {
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.ReadNotificationAsync),
            Task.FromResult(found), Actor, Proposal, CancellationToken.None);
        Status(await Controller(store.Object).ReadNotification(Proposal, default), expected);
    }

    /// <summary>
    /// Checks that the operator's inbox response passes through the saved CAPs, preference, and moderation
    /// message.
    /// </summary>
    [TestMethod]
    public async Task InboxIncludesPreferencesMatchingCapsAndRejectionReasons()
    {
        var inbox = new OperatorInbox(["00144"],
            [new(Proposal, Route, "Borghi", [], DateTime.UnixEpoch, false, false, "Museo", "Fuori tema")], false);
        using var store = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.GetInboxAsync),
            Task.FromResult(inbox), Actor, CancellationToken.None);
        Assert.AreSame(inbox, ((OkObjectResult)await Controller(store.Object).Inbox(default)).Value);
    }
}
