using System.Text.Json;
using FYI.Application;
using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Mvc;
using static tests.WebFixture;

namespace tests.Controllers;

/// <summary>
/// Public and owner-scoped read contracts for the itinerary catalog and individual route details.
/// </summary>
[TestClass]
public sealed class PublicItineraryTests
{
    private static ItinerariesController Controller(IItineraryStore store, IEconomicStopStore proposals)
    {
        var ctx = Context(SecurityManager.EditorRole, Actor.ToString());
        return Attach(new ItinerariesController(store, proposals, CreateSecurityManager(ctx)), ctx);
    }

    /// <summary>
    /// Uses an intentionally non-alphabetical catalog to verify that the controller preserves store ordering
    /// in both scopes.
    /// </summary>
    [TestMethod]
    [DataRow(true, 0)]
    [DataRow(true, 2)]
    [DataRow(false, 0)]
    [DataRow(false, 2)]
    public async Task CatalogUsesTheCorrectScopeAndPreservesOrder(bool isPublic, int count)
    {
        IReadOnlyList<ItineraryListing> rows = new[]
        {
            new ItineraryListing(Route, "Zeta", ItineraryStatus.Confirmed, ItineraryTheme.Artistico, "Il museo"),
            new ItineraryListing(Departure, "Alfa", ItineraryStatus.Confirmed, ItineraryTheme.Artistico, "Il museo civico")
        }.Take(count).ToArray();
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.GetItinerariesAsync),
            Task.FromResult(rows), isPublic ? null : Actor, CancellationToken.None,
            isPublic ? "museo" : null, isPublic ? "Artistico" : null);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var controller = Controller(store.Object, proposals.Object);
        if (isPublic)
        {
            var result = await controller.Public(default, "museo", "Artistico");
            Assert.AreSame(rows, ((OkObjectResult)result.Result!).Value);
        }
        else
        {
            var result = await controller.Mine(default);
            var summaries = (IEnumerable<ItinerarySummary>)((OkObjectResult)result.Result!).Value!;
            CollectionAssert.AreEqual(rows.Select(row => new ItinerarySummary(row.Id, row.Title, row.Status)).ToArray(), summaries.ToArray());
        }
    }

    /// <summary>
    /// Returns an absent itinerary from the scoped lookup and verifies that the controller short-circuits the
    /// proposal lookup.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task InvisibleItinerariesDoNotLoadAnyProposals(bool isPublic)
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.GetItineraryAsync),
            Task.FromResult<Itinerary?>(null), isPublic ? null : Actor, Route, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.NoCalls();
        var controller = Controller(store.Object, proposals.Object);
        var detail = isPublic ? await controller.PublicDetail(Route, default) : await controller.Detail(Route, default);
        Status(detail.Result, 404);
    }

    /// <summary>
    /// Checks fixed stop order, derived segments, map coordinates, and optional offers while protecting the
    /// public JSON shape from moderation data.
    /// </summary>
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public async Task PublicDetailReturnsFixedOrderCoordinatesAndOptionalVariants(int variantCount)
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        itinerary.Id = Route;
        var ids = itinerary.Stops.Select(stop => stop.Id).ToArray();
        IReadOnlyList<EconomicStopVariant> variants = new[]
        {
            new EconomicStopVariant(Proposal, ids[0], ids[1], "Museo", "Visita", 43m, 13m, 0m, PricingType.Free),
            new EconomicStopVariant(Arrival, ids[0], ids[1], "Mostra", "Ingresso", 44m, 14m, 5.25m, PricingType.Paid)
        }.Take(variantCount).ToArray();
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.GetItineraryAsync),
            Task.FromResult<Itinerary?>(itinerary), null, Route, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.GetPublicVariantsAsync),
            Task.FromResult(variants), Route, CancellationToken.None);
        var detail = (await Controller(store.Object, proposals.Object).PublicDetail(Route, default)).Value;
        Assert.IsNotNull(detail);
        CollectionAssert.AreEqual(ids, detail.Stops.Select(stop => stop.Id).ToArray());
        CollectionAssert.AreEqual(variants.ToArray(), detail.Variants.ToArray());
        Assert.AreEqual(new Segment(Route, ids[0], ids[1], 1), detail.Segments[0]);
        Assert.AreEqual(itinerary.Stops[0].Latitude, detail.Stops[0].Latitude);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(detail, JsonSerializerOptions.Web));
        Assert.IsFalse(json.RootElement.TryGetProperty("proposals", out _));
        Assert.IsFalse(json.RootElement.TryGetProperty("publicationHistory", out _));
    }

    /// <summary>
    /// Simulates a change of access between the itinerary and proposal lookups to verify that both reads
    /// enforce the owner scope.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task EditorDetailReturnsOnlyTheResultOfTheOwnerScopedProposalLookup(bool lostAccess)
    {
        var itinerary = TestSampleFactory.CreateSampleItinerary();
        itinerary.Id = Route;
        var variant = new EconomicStopVariant(Proposal, Departure, Arrival, "Museo", "Visita", 43m, 13m, 8m, PricingType.Paid);
        IReadOnlyList<EconomicStopProposal> owned = [
            new(variant, Route, itinerary.Title, "A", "B", "pending", "Mario", null, 2, DateTime.UnixEpoch)
        ];
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.GetItineraryAsync),
            Task.FromResult<Itinerary?>(itinerary), Actor, Route, CancellationToken.None);
        using var proposals = SingleCall<IEconomicStopStore>.Expect(nameof(IEconomicStopStore.GetForEditorAsync),
            Task.FromResult<IReadOnlyList<EconomicStopProposal>?>(lostAccess ? null : owned), Actor, Route, CancellationToken.None);
        var response = await Controller(store.Object, proposals.Object).Detail(Route, default);
        if (lostAccess) Status(response.Result, 404);
        else
        {
            Assert.IsNotNull(response.Value);
            Assert.AreSame(owned, response.Value.Proposals);
            Assert.AreSame(itinerary.PublicationHistory, response.Value.PublicationHistory);
            Assert.HasCount(0, response.Value.Variants);
        }
    }
}
