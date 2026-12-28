using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc;
using static tests.WebFixture;

namespace tests.Controllers;

/// <summary>Anonymous sharing uses only a reference or the ordered public selection.</summary>
[TestClass]
public sealed class SharedRoutesControllerTests
{
    private static SharedRoutesController Controller(ISharedRouteStore store) =>
        Attach(new SharedRoutesController(store), Context());

    [TestMethod]
    [DataRow(null)]
    [DataRow("invalid")]
    [DataRow("22222222222222222222222222222222")]
    public async Task MalformedReferencesStopBeforeTheDatabase(string? reference)
    {
        using var store = SingleCall<ISharedRouteStore>.NoCalls();
        var response = await Controller(store.Object).Open(reference, default);
        Status(response.Result, 404);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RepeatedOrEmptyExperienceIdsCannotCreateLinks(bool repeated)
    {
        using var store = SingleCall<ISharedRouteStore>.NoCalls();
        var request = new CreateSharedRoute([Proposal, repeated ? Proposal : Guid.Empty]);
        var response = await Controller(store.Object).Create(Route, request, default);
        Validation(response.Result, "experienceIds");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task SummaryAndShareRejectEmptyOrRepeatedPackageIdsBeforeSelection(bool repeated)
    {
        using var store = SingleCall<ISharedRouteStore>.NoCalls();
        var input = new CreateSharedRoute([], [Proposal, repeated ? Proposal : Guid.Empty]);
        var preview = await Controller(store.Object).Preview(Route, input, default);
        Validation(preview.Result, "packageIds");
        var link = await Controller(store.Object).Create(Route, input, default);
        Validation(link.Result, "packageIds");
    }

    [TestMethod]
    public async Task OriginalPackageRevisionsMustBePositiveAndMatchTheNumberOfPackages()
    {
        using var store = SingleCall<ISharedRouteStore>.NoCalls();
        foreach (var versions in new int[][] { [], [0], [-1], [1, 2] })
        {
            var input = new CreateSharedRoute([], [Proposal], versions);
            Validation((await Controller(store.Object).Preview(Route, input, default)).Result, "packageRevisions");
            Validation((await Controller(store.Object).Create(Route, input, default)).Result, "packageRevisions");
        }
    }

    [TestMethod]
    public async Task OnlyOrderedIdsAndCancellationAreSentToTheStore()
    {
        using var cancellation = new CancellationTokenSource();
        var link = new RouteReference(Guid.NewGuid(), DateTime.UtcNow.AddDays(1));
        Guid[] ids = [Proposal, Arrival];
        using var store = SingleCall<ISharedRouteStore>.Expect(nameof(ISharedRouteStore.CreateAsync),
            Task.FromResult<RouteReference?>(link), Route, ids, Array.Empty<Guid>(), null, cancellation.Token);
        var response = await Controller(store.Object).Create(Route, new CreateSharedRoute([.. ids]), cancellation.Token);
        var created = (CreatedAtActionResult)response.Result!;
        Assert.AreEqual(nameof(SharedRoutesController.Open), created.ActionName);
        Assert.AreEqual(link.Reference, created.RouteValues!["reference"]);
        Assert.AreSame(link, created.Value);
    }

    [TestMethod]
    [DataRow(SharedRouteStatus.Invalid, 404)]
    [DataRow(SharedRouteStatus.Unpublished, 410)]
    [DataRow(SharedRouteStatus.Withdrawn, 410)]
    public async Task UnavailableStateAlwaysReturnsOnlyAnExplanation(SharedRouteStatus status, int expected)
    {
        // Even an inconsistent provider result must not leak a route through an error response.
        var route = new SharedRoute(TestSampleFactory.CreateSampleItinerary(), [], new([], [], [], []), DateTime.UtcNow);
        using var store = SingleCall<ISharedRouteStore>.Expect(nameof(ISharedRouteStore.ResolveAsync),
            Task.FromResult<(SharedRouteStatus, SharedRoute?)>((status, route)), Route, CancellationToken.None);
        var response = await Controller(store.Object).Open(Route.ToString(), default);
        Status(response.Result, expected);
        var problem = (ProblemDetails)((ObjectResult)response.Result!).Value!;
        Assert.IsFalse(string.IsNullOrWhiteSpace(problem.Detail));
        Assert.DoesNotContain(route.Itinerary.Title, problem.Detail);
    }
}
