using System.Net;
using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging.Abstractions;

namespace FYI.IntegrationTests;

/// <summary>Runs the application startup scripts again on a populated, suite-owned database.</summary>
[TestClass]
public sealed class DatabaseInitializationTests : ApiTest
{
    [TestMethod]
    public async Task RepeatedDevelopmentStartupKeepsCatalogAccountsAndSharedRoutes()
    {
        var (_, _, id, stops) = await CreateOpenRouteAsync();
        var link = await SendAsync<RouteReference>(NewClient(), HttpMethod.Post, $"{Public}/{id}/shares",
            new CreateSharedRoute([]), HttpStatusCode.Created);
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Configuration["Demo:SeedStops"] = "true";
        var initializer = new DatabaseInitializer(IntegrationSuite.Environment.Database, builder.Environment,
            builder.Configuration, NullLogger<DatabaseInitializer>.Instance);

        var accounts = await ScalarAsync<long>("SELECT count(*) FROM fyi.users");
        var roles = await ScalarAsync<long>("SELECT count(*) FROM fyi.roles");
        Assert.IsTrue(await initializer.InitializeAsync());
        var count = await ScalarAsync<long>("SELECT count(*) FROM fyi.stop");
        Assert.IsGreaterThan((long)stops.Length, count);
        Assert.IsTrue(await initializer.InitializeAsync());

        Assert.AreEqual(count, await ScalarAsync<long>("SELECT count(*) FROM fyi.stop"));
        Assert.AreEqual(accounts, await ScalarAsync<long>("SELECT count(*) FROM fyi.users"));
        Assert.AreEqual(roles, await ScalarAsync<long>("SELECT count(*) FROM fyi.roles"));
        var summary = await GetAsync<SharedRouteSummary>(NewClient(), $"{Itineraries}/shared/{link.Reference}");
        Assert.AreEqual(id, summary.Itinerary.Id);
        CollectionAssert.AreEqual(stops, summary.Itinerary.Stops.Select(stop => stop.Id).ToArray());
        Assert.AreEqual(link.ExpiresAt, summary.ExpiresAt);
    }
}
