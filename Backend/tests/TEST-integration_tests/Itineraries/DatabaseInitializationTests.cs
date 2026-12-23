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
    public async Task ExistingStopsGainAnUnspecifiedScheduleOnStartup()
    {
        var editor = await LoginAsync();
        var stop = await CreateStopAsync(editor, StopInput());
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        var initializer = new DatabaseInitializer(IntegrationSuite.Environment.Database, builder.Environment,
            builder.Configuration, NullLogger<DatabaseInitializer>.Instance);

        await ExecuteAsync("ALTER TABLE fyi.stop DROP COLUMN week_schedule");
        try
        {
            Assert.IsTrue(await initializer.InitializeAsync());
            Assert.IsTrue(await ScalarAsync<bool>(
                "SELECT week_schedule IS NULL FROM fyi.stop WHERE id = @id", ("id", stop.Id)));
            var existing = (await GetAsync<Stop[]>(editor, Catalog)).Single();
            Assert.AreEqual(stop.Id, existing.Id);
            Assert.HasCount(7, existing.WeekSchedule!);
        }
        finally
        {
            await ExecuteAsync("ALTER TABLE fyi.stop ADD COLUMN IF NOT EXISTS week_schedule jsonb");
        }
    }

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
        await ExecuteAsync("""
            UPDATE fyi.stop SET week_schedule = '{"Monday":{"open":"09:15:00","close":"17:30:00"}}'::jsonb
            WHERE id = @id
            """, ("id", stops[0]));
        Assert.IsTrue(await initializer.InitializeAsync());
        var count = await ScalarAsync<long>("SELECT count(*) FROM fyi.stop");
        Assert.IsGreaterThan((long)stops.Length, count);
        Assert.IsTrue(await initializer.InitializeAsync());

        Assert.AreEqual(count, await ScalarAsync<long>("SELECT count(*) FROM fyi.stop"));
        Assert.AreEqual(accounts, await ScalarAsync<long>("SELECT count(*) FROM fyi.users"));
        Assert.AreEqual(roles, await ScalarAsync<long>("SELECT count(*) FROM fyi.roles"));
        Assert.IsTrue(await ScalarAsync<bool>("""
            SELECT week_schedule = '{"Monday":{"open":"09:15:00","close":"17:30:00"}}'::jsonb
            FROM fyi.stop WHERE id = @id
            """, ("id", stops[0])));
        var summary = await GetAsync<SharedRouteSummary>(NewClient(), $"{Itineraries}/shared/{link.Reference}");
        Assert.AreEqual(id, summary.Itinerary.Id);
        CollectionAssert.AreEqual(stops, summary.Itinerary.Stops.Select(stop => stop.Id).ToArray());
        Assert.AreEqual(link.ExpiresAt, summary.ExpiresAt);
    }
}
