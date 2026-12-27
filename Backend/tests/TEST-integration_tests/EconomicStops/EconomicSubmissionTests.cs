using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.IntegrationTests;

/// <summary>
/// Operator discovery of open itineraries and submission of priced, geolocated experiences on directed
/// segments.
/// </summary>
[TestClass]
public sealed class EconomicSubmissionTests : ApiTest
{
    /// <summary>
    /// Mixes open, closed, draft, and legacy routes to check opportunity eligibility, title ordering, and
    /// updates after participation changes.
    /// </summary>
    [TestMethod]
    public async Task OpportunitiesIncludeOnlyPublishedOpenRoutesWithAVisitSegment()
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        var stops = await CreateStopsAsync(editor);
        var zeta = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Ville");
        var alpha = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Borghi");
        var closed = await CreateItineraryAsync(editor, stops, publish: true, title: "Musei");
        await CreateItineraryAsync(editor, stops, open: true, title: "Proposta");
        var legacy = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Percorso storico");
        await ExecuteAsync("DELETE FROM fyi.itinerary_stops WHERE itinerary_id = @id AND stop_id <> @first",
            ("id", legacy), ("first", stops[0]));

        var open = await GetAsync<OpenItinerary[]>(economicOperator, Proposals + "/open");
        CollectionAssert.AreEqual(new[] { new OpenItinerary(alpha, "Borghi"), new OpenItinerary(zeta, "Ville") }, open);

        await SetParticipationAsync(editor, alpha, false);
        await SetParticipationAsync(editor, closed, true);
        var updated = await GetAsync<OpenItinerary[]>(economicOperator, Proposals + "/open");
        CollectionAssert.AreEqual(new[] { new OpenItinerary(closed, "Musei"), new OpenItinerary(zeta, "Ville") }, updated);
    }

    /// <summary>
    /// Checks the distinct HTTP responses for closed or draft routes and missing or deleted routes, with no
    /// proposal persisted.
    /// </summary>
    [TestMethod]
    [DataRow("closed", 409)]
    [DataRow("draft", 409)]
    [DataRow("missing", 404)]
    [DataRow("deleted", 404)]
    public async Task IneligibleRoutesCannotReceiveProposals(string state, int expected)
    {
        var editor = await LoginAsync();
        var economicOperator = await LoginAsync("economicoperator");
        var stops = await CreateStopsAsync(editor);
        var id = state == "missing" ? Guid.NewGuid() : await CreateItineraryAsync(editor, stops,
            open: state is "draft" or "deleted", publish: state != "draft");
        if (state == "deleted")
            await ExpectAsync(editor, HttpMethod.Delete, $"{Itineraries}/{id}", HttpStatusCode.NoContent);

        await ExpectAsync(economicOperator, HttpMethod.Post, Proposals, (HttpStatusCode)expected,
            Experience(id, stops[0], stops[1]));
        Assert.HasCount(0, await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine"));
        Assert.AreEqual(0L, await ScalarAsync<long>("SELECT count(*) FROM fyi.economic_stop_proposal"));
    }

    /// <summary>
    /// Tests reversed and non-adjacent endpoints and endpoints that form a valid segment only on a different
    /// itinerary.
    /// </summary>
    [TestMethod]
    [DataRow("reversed")]
    [DataRow("non-adjacent")]
    [DataRow("wrong-itinerary")]
    [DataRow("unknown-endpoint")]
    public async Task AProposalRequiresAnAdjacentSegmentInTheRightDirection(string defect)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var (departure, arrival) = defect switch
        {
            "reversed" => (stops[1], stops[0]),
            "non-adjacent" => (stops[0], stops[2]),
            "wrong-itinerary" => (stops[2], stops[0]),
            _ => (stops[0], Guid.NewGuid())
        };
        if (defect == "wrong-itinerary")
            await CreateItineraryAsync(editor, [departure, arrival], open: true, publish: true, title: "Altro percorso");

        var problem = await SendAsync<JsonElement>(economicOperator, HttpMethod.Post, Proposals,
            Experience(id, departure, arrival), HttpStatusCode.BadRequest);

        HasError(problem, "segment");
        Assert.HasCount(0, await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id)));
    }

    /// <summary>
    /// Varies one request field at a time to verify the input error key and the absence of a pending
    /// proposal.
    /// </summary>
    [TestMethod]
    [DataRow("name", null)]
    [DataRow("name", " ")]
    [DataRow("description", "\n")]
    [DataRow("description", "Visita\0riservata")]
    [DataRow("latitude", null)]
    [DataRow("latitude", "-90.001")]
    [DataRow("latitude", "90.001")]
    [DataRow("longitude", null)]
    [DataRow("longitude", "-180.001")]
    [DataRow("longitude", "180.001")]
    [DataRow("price", null)]
    [DataRow("price", "-0.01")]
    [DataRow("price", "9.999")]
    [DataRow("price", "10000000")]
    [DataRow("itineraryId", null)]
    [DataRow("segment", "empty-departure")]
    [DataRow("segment", "empty-arrival")]
    [DataRow("segment", "same-stop")]
    public async Task InvalidProposalDataCannotReachPersistence(string field, string? value)
    {
        var (_, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]);
        input = field switch
        {
            "name" => input with { Name = value },
            "description" => input with { Description = value },
            "latitude" => input with { Latitude = ParseOptionalDecimal(value) },
            "longitude" => input with { Longitude = ParseOptionalDecimal(value) },
            "price" => input with { Price = ParseOptionalDecimal(value) },
            "itineraryId" => input with { ItineraryId = Guid.Empty },
            "segment" when value == "empty-departure" => input with { DepartureStopId = Guid.Empty },
            "segment" when value == "empty-arrival" => input with { ArrivalStopId = Guid.Empty },
            "segment" => input with { ArrivalStopId = input.DepartureStopId },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        var problem = await SendAsync<JsonElement>(economicOperator, HttpMethod.Post, Proposals,
            input, HttpStatusCode.BadRequest);

        HasError(problem, field);
        Assert.HasCount(0, await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine"));
    }

    /// <summary>
    /// Approves experiences at price and coordinate boundaries and reads their exact values back through the
    /// anonymous route endpoint.
    /// </summary>
    [TestMethod]
    [DataRow("0", -90, 180)]
    [DataRow("0.01", 90, -180)]
    [DataRow("28.50", 0, 0)]
    [DataRow("9999999.99", 90, 180)]
    public async Task BothFreeAndPaidExperiencesExposeTheExactPriceAndCoordinates(
        string price, int latitude, int longitude)
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[0], stops[1]) with
        {
            Price = ParseOptionalDecimal(price),
            Latitude = latitude,
            Longitude = longitude
        };
        var proposal = await SubmitAsync(economicOperator, input);
        await ReviewAsync(editor, id, proposal);

        var detail = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}");
        Assert.AreEqual(new EconomicStopVariant(proposal, stops[0], stops[1], input.Name!, input.Description!,
            latitude, longitude, input.Price!.Value, price == "0" ? PricingType.Free : PricingType.Paid),
            detail.Variants.Single());
    }

    /// <summary>
    /// Compares the editor and operator views of one pending offer, including trimmed text, route and segment
    /// labels, price, coordinates, and revision.
    /// </summary>
    [TestMethod]
    public async Task BothSidesSeeTheSameProposalWithOperatorLocationSegmentAndPrice()
    {
        var (editor, economicOperator, id, stops) = await CreateOpenRouteAsync();
        var input = Experience(id, stops[1], stops[2], "  Cantina storica  ") with
        {
            Description = "  Visita ai vigneti  ",
            Latitude = 43.5342m,
            Longitude = 13.43025m,
            Price = 19.99m
        };
        var proposalId = await SubmitAsync(economicOperator, input);
        var editorView = (await GetAsync<EconomicStopProposal[]>(editor, ReviewPath(id))).Single();
        var operatorView = (await GetAsync<EconomicStopProposal[]>(economicOperator, Proposals + "/mine")).Single();

        Assert.AreEqual(operatorView, editorView);
        Assert.AreEqual(id, editorView.ItineraryId);
        Assert.AreEqual(Editorial.Title, editorView.ItineraryTitle);
        Assert.AreEqual("Operatore Demo", editorView.OperatorName);
        Assert.AreEqual("Tappa 2", editorView.DepartureName);
        Assert.AreEqual("Tappa 3", editorView.ArrivalName);
        Assert.AreEqual("pending", editorView.Status);
        Assert.AreEqual(1, editorView.Revision);
        Assert.IsNull(editorView.RejectionReason);
        Assert.AreEqual(new EconomicStopVariant(proposalId, stops[1], stops[2], "Cantina storica",
            "Visita ai vigneti", 43.5342m, 13.43025m, 19.99m, PricingType.Paid), editorView.Stop);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{id}")).Variants);
    }
}
