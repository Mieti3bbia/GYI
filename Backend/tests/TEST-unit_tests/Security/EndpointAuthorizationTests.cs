using System.Reflection;
using FYI.Application;
using FYI.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace tests.Security;

/// <summary>
/// Authorization policies derived from MVC controller and action metadata.
/// </summary>
[TestClass]
public sealed class EndpointAuthorizationTests
{
    private static readonly ServiceProvider Services = new ServiceCollection()
        .AddLogging().AddAuthorization().BuildServiceProvider();

    /// <summary>Supplies the expected role for each private itinerary, catalog, and economic stop action.</summary>
    public static IEnumerable<object[]> ProtectedEndpoints()
    {
        foreach (var action in new[]
        {
            nameof(ItinerariesController.Create), nameof(ItinerariesController.Mine),
            nameof(ItinerariesController.Detail), nameof(ItinerariesController.Delete),
            nameof(ItinerariesController.Update), nameof(ItinerariesController.ProposeRevision),
            nameof(ItinerariesController.Confirm), nameof(ItinerariesController.UpdateParticipation),
            nameof(ItinerariesController.Withdraw), nameof(ItinerariesController.Republish),
            nameof(ItinerariesController.UpdateStops), nameof(ItinerariesController.SetRanking)
        })
            yield return [typeof(ItinerariesController), action, SecurityManager.EditorRole];

        foreach (var action in new[] { nameof(StopsController.Create), nameof(StopsController.Fixed), nameof(StopsController.Get) })
            yield return [typeof(StopsController), action, SecurityManager.EditorRole];

        foreach (var action in new[] { nameof(EconomicStopsController.ForEditor), nameof(EconomicStopsController.Review), nameof(EconomicStopsController.Remove) })
            yield return [typeof(EconomicStopsController), action, SecurityManager.EditorRole];

        foreach (var action in new[]
        {
            nameof(EconomicStopsController.Open), nameof(EconomicStopsController.Mine),
            nameof(EconomicStopsController.Opportunities), nameof(EconomicStopsController.SaveArea),
            nameof(EconomicStopsController.ClearArea),
            nameof(EconomicStopsController.History), nameof(EconomicStopsController.Revise),
            nameof(EconomicStopsController.Resubmit), nameof(EconomicStopsController.Copy),
            nameof(EconomicStopsController.Withdraw), nameof(EconomicStopsController.Inbox),
            nameof(EconomicStopsController.ChangeActivityCap), nameof(EconomicStopsController.ReadNotification),
            nameof(EconomicStopsController.UpdateNotificationSettings), nameof(EconomicStopsController.Submit)
        })
            yield return [typeof(EconomicStopsController), action, SecurityManager.OperatorRole];

        foreach (var action in new[] { nameof(PackagesController.Mine), nameof(PackagesController.Create),
                     nameof(PackagesController.Update), nameof(PackagesController.Delete), nameof(PackagesController.History) })
            yield return [typeof(PackagesController), action, SecurityManager.OperatorRole];
        yield return [typeof(PackagesController), nameof(PackagesController.Review), SecurityManager.EditorRole];
        yield return [typeof(RatingsController), nameof(RatingsController.ForEditor), SecurityManager.EditorRole];
        yield return [typeof(RatingsController), nameof(RatingsController.Hide), SecurityManager.EditorRole];
    }

    /// <summary>
    /// Combines controller and action attributes with the real policy provider and evaluates the allowed
    /// role, the other role, and a guest.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(ProtectedEndpoints))]
    public async Task PrivateEndpointRequiresItsExactRole(Type controller, string action, string allowed)
    {
        var method = controller.GetMethod(action);
        Assert.IsNotNull(method);
        Assert.IsTrue(method.IsDefined(typeof(HttpMethodAttribute)));
        var metadata = controller.GetCustomAttributes(inherit: true).Concat(method.GetCustomAttributes(inherit: true)).ToArray();
        Assert.IsFalse(metadata.OfType<IAllowAnonymous>().Any());
        var provider = Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var policy = await AuthorizationPolicy.CombineAsync(provider, metadata.OfType<IAuthorizeData>());
        Assert.IsNotNull(policy);
        var auth = Services.GetRequiredService<IAuthorizationService>();
        var other = allowed == SecurityManager.EditorRole ? SecurityManager.OperatorRole : SecurityManager.EditorRole;

        Assert.IsTrue((await auth.AuthorizeAsync(WebFixture.Context(allowed).User, null, policy)).Succeeded);
        Assert.IsFalse((await auth.AuthorizeAsync(WebFixture.Context(other).User, null, policy)).Succeeded);
        Assert.IsFalse((await auth.AuthorizeAsync(WebFixture.Context().User, null, policy)).Succeeded);
    }

    /// <summary>
    /// Checks that both public itinerary actions explicitly allow anonymous access under the editor
    /// controller's policy.
    /// </summary>
    [TestMethod]
    [DataRow(nameof(ItinerariesController.Public))]
    [DataRow(nameof(ItinerariesController.PublicDetail))]
    public void TouristsCanAccessThePublicCatalog(string action)
    {
        var method = typeof(ItinerariesController).GetMethod(action);
        Assert.IsNotNull(method);
        Assert.IsTrue(method.IsDefined(typeof(AllowAnonymousAttribute)));
    }

    [TestMethod]
    [DataRow(nameof(RatingsController.Public))]
    [DataRow(nameof(RatingsController.Save))]
    [DataRow(nameof(RatingsController.Delete))]
    public void RatingsDoNotRequireATouristAccount(string action) =>
        Assert.IsTrue(typeof(RatingsController).GetMethod(action)!.IsDefined(typeof(AllowAnonymousAttribute)));
}
