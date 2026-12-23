using FYI.Application;
using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc;
using static tests.WebFixture;

namespace tests.Controllers;

/// <summary>
/// Catalog validation and store calls from the editor stop endpoints without a database connection.
/// </summary>
[TestClass]
public sealed class StopsControllerTests
{
    /// <summary>Baseline valid payload used for catalog stops and inline itinerary stops.</summary>
    internal static readonly DraftStopDetails Valid =
        new("Museo", "Visita", 43.5m, 13.5m, "00144", 2m, null, "Roma", "RM", null);

    private static StopsController Controller(IItineraryStore store)
    {
        var ctx = Context(SecurityManager.EditorRole, Actor.ToString());
        return Attach(new StopsController(store, CreateSecurityManager(ctx)), ctx);
    }

    /// <summary>
    /// Varies one text field at a time to check required, whitespace-only, and embedded-null validation
    /// before persistence.
    /// </summary>
    [TestMethod]
    [DataRow("name", null)]
    [DataRow("name", " \t")]
    [DataRow("name", "x\0y")]
    [DataRow("description", "")]
    [DataRow("description", "x\0y")]
    [DataRow("municipality", null)]
    [DataRow("municipality", "　")]
    [DataRow("province", " ")]
    [DataRow("province", "x\0y")]
    public async Task RequiredTextIsValidated(string field, string? value)
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        var input = field switch
        {
            "name" => Valid with { Name = value },
            "description" => Valid with { Description = value },
            "municipality" => Valid with { Municipality = value },
            _ => Valid with { Province = value }
        };
        Validation((await Controller(store.Object).Create(input, default)).Result, field);
    }

    /// <summary>
    /// Checks malformed, zero, and non-ASCII CAP values against the catalog request contract.
    /// </summary>
    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("00000")]
    [DataRow("1234")]
    [DataRow("123456")]
    [DataRow(" 0123")]
    [DataRow("12A45")]
    [DataRow("１２３４５")]
    [DataRow("١٢٣٤٥")]
    public async Task RejectsInvalidPostalCodes(string? cap)
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        Validation((await Controller(store.Object).Create(Valid with { Cap = cap }, default)).Result, "cap");
    }

    /// <summary>
    /// Checks missing and out-of-range coordinates and invalid prices using decimal input that can express
    /// the exact boundary.
    /// </summary>
    [TestMethod]
    [DataRow("latitude", null)]
    [DataRow("latitude", "90.00001")]
    [DataRow("latitude", "-90.00001")]
    [DataRow("longitude", null)]
    [DataRow("longitude", "180.00001")]
    [DataRow("longitude", "-180.00001")]
    [DataRow("price", null)]
    [DataRow("price", "-0.01")]
    [DataRow("price", "0.001")]
    public async Task RejectsInvalidNumericFields(string field, string? value)
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        decimal? number = value is null ? null : decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        var input = field switch
        {
            "latitude" => Valid with { Latitude = number },
            "longitude" => Valid with { Longitude = number },
            _ => Valid with { Price = number }
        };
        Validation((await Controller(store.Object).Create(input, default)).Result, field);
    }

    /// <summary>
    /// Checks that only complete HTTP or HTTPS source addresses with usable text pass the URL validation
    /// boundary.
    /// </summary>
    [TestMethod]
    [DataRow("example.org")]
    [DataRow("/relative")]
    [DataRow("ftp://example.org/stop")]
    [DataRow("file:///tmp/stop")]
    [DataRow("javascript:alert(1)")]
    [DataRow("https://")]
    [DataRow("https://example.org/ta\tppa")]
    public async Task RejectsUnsupportedSourceUrls(string url)
    {
        using var store = SingleCall<IItineraryStore>.NoCalls();
        Validation((await Controller(store.Object).Create(Valid with { SourceUrl = url }, default)).Result, "sourceUrl");
    }

    /// <summary>
    /// Checks that a valid stop preserves exact input values, the actor, and the caller's cancellation token
    /// when saved.
    /// </summary>
    [TestMethod]
    [DataRow(90, 180, "00001", null)]
    [DataRow(-90, -180, "99999", "http://example.org/stop")]
    [DataRow(0, 0, "00144", " https://example.org/stop ")]
    [DataRow(44, -15, "00144", "  ")]
    public async Task ValidBoundaryStopsAreSentToTheStore(int lat, int lon, string cap, string? url)
    {
        using var cancellation = new CancellationTokenSource();
        var input = Valid with { Latitude = lat, Longitude = lon, Cap = cap, SourceUrl = url, Price = 0 };
        var created = TestSampleFactory.CreateSampleStop();
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.CreateCatalogStopAsync),
            Task.FromResult<Stop?>(created), Actor, input, cancellation.Token);
        var result = (await Controller(store.Object).Create(input, cancellation.Token)).Result;
        Status(result, 201);
        Assert.AreSame(created, ((ObjectResult)result!).Value);
    }

    /// <summary>
    /// Stubs a catalog uniqueness conflict and checks for HTTP 409 from the creation action.
    /// </summary>
    [TestMethod]
    public async Task DuplicateCatalogStopReturnsConflict()
    {
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.CreateCatalogStopAsync),
            Task.FromResult<Stop?>(null), Actor, Valid, CancellationToken.None);
        Status((await Controller(store.Object).Create(Valid, default)).Result, 409);
    }

    /// <summary>
    /// Checks that the general and fixed catalog actions forward their respective eligibility filter to the
    /// store.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CatalogEndpointsRequestTheCorrectFilter(bool fixedOnly)
    {
        IReadOnlyList<Stop> stops = [TestSampleFactory.CreateSampleStop()];
        using var store = SingleCall<IItineraryStore>.Expect(nameof(IItineraryStore.GetStopsAsync),
            Task.FromResult(stops), fixedOnly, CancellationToken.None);
        var controller = Controller(store.Object);
        var result = fixedOnly ? await controller.Fixed(default) : await controller.Get(default);
        Status(result.Result, 200);
        Assert.AreSame(stops, ((OkObjectResult)result.Result!).Value);
    }
}
