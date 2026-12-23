using System.Net;
using System.Text.Json;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>
/// Fixed stop validation, persistence, and eligibility as exercised through the catalog API.
/// </summary>
[TestClass]
public sealed class CatalogTests : ApiTest
{
    [TestMethod]
    public async Task WeeklySchedulesRoundTripAndPreserveAuditFields()
    {
        var editor = await LoginAsync();
        var actor = (await GetAsync<Identity>(editor, Session)).Id;
        var schedule = new Dictionary<DayOfWeek, Stop.TimeLapse>
        {
            [DayOfWeek.Monday] = new(new TimeOnly(9, 15), new TimeOnly(17, 30))
        };
        var scheduled = await CreateStopAsync(editor, StopInput(1) with { WeekSchedule = schedule });
        var closed = await CreateStopAsync(editor, StopInput(2) with { WeekSchedule = [] });
        var unspecified = await CreateStopAsync(editor, StopInput(3));

        var listed = await GetAsync<Stop[]>(editor, Catalog + "/fixed");
        var savedSchedule = listed.Single(stop => stop.Id == scheduled.Id);
        Assert.IsNotNull(savedSchedule.WeekSchedule);
        Assert.HasCount(1, savedSchedule.WeekSchedule);
        Assert.AreEqual(new TimeOnly(9, 15), savedSchedule.WeekSchedule[DayOfWeek.Monday].Open);
        Assert.AreEqual(new TimeOnly(17, 30), savedSchedule.WeekSchedule[DayOfWeek.Monday].Close);
        Assert.AreEqual(actor, savedSchedule.ProposedBy);
        Assert.AreEqual(actor, savedSchedule.ApprovedBy);
        Assert.IsNotNull(savedSchedule.CreatedAt);
        Assert.IsNotNull(savedSchedule.ApprovedAt);
        Assert.HasCount(0, listed.Single(stop => stop.Id == closed.Id).WeekSchedule!);
        Assert.HasCount(7, listed.Single(stop => stop.Id == unspecified.Id).WeekSchedule!);
        Assert.IsTrue(await ScalarAsync<bool>(
            "SELECT week_schedule IS NULL FROM fyi.stop WHERE id = @id", ("id", unspecified.Id)));
        Assert.IsTrue(await ScalarAsync<bool>(
            "SELECT week_schedule = '{}'::jsonb FROM fyi.stop WHERE id = @id", ("id", closed.Id)));
    }

    /// <summary>
    /// Reads a created stop back under a different editor to verify shared visibility, trimmed text, exact
    /// coordinates, CAP formatting, and audit attribution.
    /// </summary>
    [TestMethod]
    public async Task CatalogStopRoundTripsItsMetadataAndAuditFields()
    {
        var editor = await LoginAsync("editor2");
        var actor = (await GetAsync<Identity>(editor, Session)).Id;
        var input = new DraftStopDetails("  Museo civico  ", "  Visita alle collezioni  ",
            41.90234m, 12.49321m, "00144", 8.45m, null, "  Roma  ", "  RM  ", "  https://example.test/museo  ",
            "  https://example.test/museo.jpg  ");
        var created = await CreateStopAsync(editor, input);
        var fixedStop = (await GetAsync<Stop[]>(await LoginAsync(), Catalog + "/fixed")).Single();

        Assert.AreEqual(created.Id, fixedStop.Id);
        Assert.AreEqual("Museo civico", fixedStop.Name);
        Assert.AreEqual("Visita alle collezioni", fixedStop.Description);
        Assert.AreEqual(input.Latitude, fixedStop.Latitude);
        Assert.AreEqual(input.Longitude, fixedStop.Longitude);
        Assert.AreEqual(input.Price, fixedStop.Price);
        Assert.AreEqual(input.Cap, fixedStop.Cap);
        Assert.AreEqual("Roma", fixedStop.Municipality);
        Assert.AreEqual("RM", fixedStop.Province);
        Assert.AreEqual("https://example.test/museo", fixedStop.SourceUrl);
        Assert.AreEqual("https://example.test/museo.jpg", fixedStop.CoverImageUrl);
        Assert.AreEqual("Accepted", fixedStop.Status);
        Assert.IsTrue(fixedStop.IsFixed);
        Assert.IsTrue(fixedStop.CanAddToItinerary);
        Assert.AreEqual(actor, fixedStop.ProposedBy);
        Assert.AreEqual(actor, fixedStop.ApprovedBy);
        Assert.IsNotNull(fixedStop.ApprovedAt);
        Assert.AreEqual(fixedStop.CreatedAt, fixedStop.ApprovedAt);
    }

    /// <summary>
    /// Submits one invalid catalog field per case and checks the field-specific validation error and the
    /// absence of a stored stop.
    /// </summary>
    [TestMethod]
    [DataRow("name", null)]
    [DataRow("name", " \t")]
    [DataRow("name", "Museo\0invalido")]
    [DataRow("description", "")]
    [DataRow("description", "\n")]
    [DataRow("municipality", null)]
    [DataRow("province", " ")]
    [DataRow("cap", null)]
    [DataRow("cap", "00000")]
    [DataRow("cap", "1440")]
    [DataRow("cap", "001440")]
    [DataRow("cap", "00A44")]
    [DataRow("cap", " 00144")]
    [DataRow("cap", "１２３４５")]
    [DataRow("latitude", null)]
    [DataRow("latitude", "-90.0001")]
    [DataRow("latitude", "90.0001")]
    [DataRow("longitude", null)]
    [DataRow("longitude", "-180.0001")]
    [DataRow("longitude", "180.0001")]
    [DataRow("price", null)]
    [DataRow("price", "-0.01")]
    [DataRow("price", "8.123")]
    [DataRow("sourceUrl", "/museo")]
    [DataRow("coverImageUrl", "javascript:alert(1)")]
    [DataRow("coverImageUrl", "/photo.jpg")]
    [DataRow("sourceUrl", "ftp://example.test/museo")]
    [DataRow("sourceUrl", "https://")]
    [DataRow("sourceUrl", "https://example.test/mu\nseo")]
    public async Task InvalidStopInputDoesNotWriteToTheCatalog(string field, string? value)
    {
        var editor = await LoginAsync();
        var input = StopInput();
        input = field switch
        {
            "name" => input with { Name = value },
            "description" => input with { Description = value },
            "municipality" => input with { Municipality = value },
            "province" => input with { Province = value },
            "cap" => input with { Cap = value },
            "latitude" => input with { Latitude = ParseOptionalDecimal(value) },
            "longitude" => input with { Longitude = ParseOptionalDecimal(value) },
            "price" => input with { Price = ParseOptionalDecimal(value) },
            "sourceUrl" => input with { SourceUrl = value },
            "coverImageUrl" => input with { CoverImageUrl = value },
            _ => throw new ArgumentOutOfRangeException(nameof(field))
        };
        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Post, Catalog, input, HttpStatusCode.BadRequest);

        HasError(problem, field);
        Assert.HasCount(0, await GetAsync<Stop[]>(editor, Catalog));
    }

    /// <summary>
    /// Uses the inclusive coordinate and CAP boundaries to check that PostgreSQL and the fixed-stop response
    /// preserve their values exactly.
    /// </summary>
    [TestMethod]
    [DataRow(-90, -180, "00001")]
    [DataRow(-90, 180, "99999")]
    [DataRow(90, -180, "00144")]
    [DataRow(90, 180, "60121")]
    [DataRow(0, 0, "01000")]
    public async Task CoordinateAndCapBoundariesArePersisted(int latitude, int longitude, string cap)
    {
        var editor = await LoginAsync();
        var input = StopInput(cap: cap) with { Latitude = latitude, Longitude = longitude, SourceUrl = " " };
        var stop = await CreateStopAsync(editor, input);
        var listed = (await GetAsync<Stop[]>(editor, Catalog + "/fixed")).Single();

        Assert.AreEqual(stop.Id, listed.Id);
        Assert.AreEqual((decimal)latitude, listed.Latitude);
        Assert.AreEqual((decimal)longitude, listed.Longitude);
        Assert.AreEqual(cap, listed.Cap);
        Assert.AreEqual(0m, listed.Price);
        Assert.IsNull(listed.SourceUrl);
    }

    /// <summary>
    /// Exercises each catalog uniqueness rule and verifies that a competing request leaves the original
    /// record intact.
    /// </summary>
    [TestMethod]
    [DataRow("name")]
    [DataRow("coordinates")]
    [DataRow("sourceUrl")]
    public async Task AConflictLeavesTheOriginalCatalogStopIntact(string duplicate)
    {
        var editor = await LoginAsync();
        var original = StopInput();
        if (duplicate == "sourceUrl") original = original with { SourceUrl = "https://example.test/site" };
        var first = await CreateStopAsync(editor, original);
        var second = duplicate switch
        {
            "name" => StopInput(2) with { Name = $" {original.Name} " },
            "coordinates" => StopInput(2) with { Latitude = original.Latitude, Longitude = original.Longitude },
            _ => StopInput(2) with { SourceUrl = $" {original.SourceUrl} " }
        };

        await ExpectAsync(await LoginAsync("editor2"), HttpMethod.Post, Catalog, HttpStatusCode.Conflict, second);
        Assert.AreEqual(first.Id, (await GetAsync<Stop[]>(editor, Catalog)).Single().Id);
    }

    /// <summary>
    /// Creates two sourced entries for the same site so the test distinguishes URL uniqueness from
    /// manual-stop identity.
    /// </summary>
    [TestMethod]
    public async Task DistinctSourcesMayDescribeStopsAtTheSameSite()
    {
        var editor = await LoginAsync();
        var input = StopInput();
        var first = await CreateStopAsync(editor, input with { SourceUrl = "https://example.test/catalogue" });
        var second = await CreateStopAsync(editor, input with { SourceUrl = "http://example.test/archive" });
        Assert.AreNotEqual(first.Id, second.Id);
        CollectionAssert.AreEquivalent(new[] { first.Id, second.Id },
            (await GetAsync<Stop[]>(editor, Catalog + "/fixed")).Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Creates stops out of display order to verify the API sorts by province, then municipality, then name.
    /// </summary>
    [TestMethod]
    public async Task TheCatalogIsSortedByProvinceMunicipalityAndName()
    {
        var editor = await LoginAsync();
        var rome = await CreateStopAsync(editor, StopInput(1) with { Province = "RM", Municipality = "Roma" });
        var jesi = await CreateStopAsync(editor, StopInput(2) with { Municipality = "Jesi" });
        var second = await CreateStopAsync(editor, StopInput(3) with { Name = "Porta" });
        var first = await CreateStopAsync(editor, StopInput(4) with { Name = "Bastione" });
        CollectionAssert.AreEqual(new[] { first.Id, second.Id, jesi.Id, rome.Id },
            (await GetAsync<Stop[]>(editor, Catalog + "/fixed")).Select(stop => stop.Id).ToArray());
    }

    /// <summary>
    /// Seeds rows that can exist in an older database and compares the general catalog with the stricter
    /// itinerary picker.
    /// </summary>
    [TestMethod]
    [DataRow("not-fixed")]
    [DataRow("proposed")]
    [DataRow("blank-description")]
    public async Task LegacyUnusableStopsAreExcludedFromTheFixedCatalog(string state)
    {
        var editor = await LoginAsync();
        var ids = await CreateStopsAsync(editor);
        await ExecuteAsync("""
            UPDATE fyi.stop
            SET is_fixed = @state <> 'not-fixed',
                status = CASE WHEN @state = 'proposed' THEN 'Proposed' ELSE status END,
                description = CASE WHEN @state = 'blank-description' THEN ' ' ELSE description END
            WHERE id = @id
            """, ("state", state), ("id", ids[0]));

        var catalog = await GetAsync<Stop[]>(editor, Catalog);
        Assert.IsFalse(catalog.Single(stop => stop.Id == ids[0]).CanAddToItinerary);
        CollectionAssert.AreEquivalent(ids[1..],
            (await GetAsync<Stop[]>(editor, Catalog + "/fixed")).Select(stop => stop.Id).ToArray());
    }
}
