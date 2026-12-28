using System.Net;
using System.Text.Json;
using FYI.Controllers;
using FYI.Managers.Database;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging.Abstractions;

namespace FYI.IntegrationTests;

/// <summary>US10. The package ID follows the visitor, while the review targets exactly one revision.</summary>
public sealed partial class PackageTests
{
    private static object Edit(int revision, decimal price, params Guid[] experiences) =>
        new { name = $"Nuova offerta {revision + 1}", price, experienceIds = experiences, revision };

    private static async Task<Guid> ApprovedAsync(HttpClient owner, HttpClient editor, Guid route, Guid first, Guid second)
    {
        var id = await CreateAsync(owner, Offer(first, second));
        await ApproveAsync(editor, route, id);
        return id;
    }

    private static Task<PackageHistoryEntry[]> HistoryAsync(HttpClient actor, Guid id) =>
        GetAsync<PackageHistoryEntry[]>(actor, $"{Mine}/{id}/history");

    [TestMethod]
    public async Task EditValidatesOwnerSegmentAndDiscountBeforeCreatingAnyVersion()
    {
        var (editor, owner, route, stops, first, second) = await PairAsync();
        var id = await ApprovedAsync(owner, editor, route, first, second);
        var other = await LoginAsync("economicoperator2");
        var foreign = await AddAsync(other, editor, route, stops[0], stops[1], "Cena", 22);
        var next = await AddAsync(owner, editor, route, stops[1], stops[2], "Giardino", 22);
        var pending = await SubmitAsync(owner, Experience(route, stops[0], stops[1], "Ingresso"));
        var path = $"{Mine}/{id}";
        await ExpectAsync(other, HttpMethod.Put, path, HttpStatusCode.NotFound, Edit(1, 21, first, second));
        await ExpectAsync(other, HttpMethod.Get, path + "/history", HttpStatusCode.NotFound);
        await ExpectAsync(editor, HttpMethod.Get, path + "/history", HttpStatusCode.Forbidden);
        await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.BadRequest, Edit(1, 10, first));
        foreach (var bad in new[] { first, foreign, next, pending })
            await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.BadRequest, Edit(1, 10, first, bad));
        foreach (var price in new[] { 0m, -1m, 1.234m, 40m })
        {
            var problem = await SendAsync<JsonElement>(owner, HttpMethod.Put, path, Edit(1, price, first, second),
                HttpStatusCode.BadRequest);
            Assert.AreEqual(39.99m, problem.GetProperty("maximumPrice").GetDecimal());
        }
        Assert.AreEqual("approved", (await HistoryAsync(owner, id)).Single().Package.Status);
    }

    [TestMethod]
    public async Task ApprovalAtomicallyReplacesThePublicVersionAndUpdatesAnExistingShareAndPreview()
    {
        var (editor, owner, route, stops, first, second) = await PairAsync();
        var third = await AddAsync(owner, editor, route, stops[0], stops[1], "Museo", 18);
        var id = await ApprovedAsync(owner, editor, route, first, second);
        var visitor = NewClient();
        var summary = $"{Public}/{route}/summary";
        var share = await SendAsync<RouteReference>(visitor, HttpMethod.Post, $"{Public}/{route}/shares",
            new CreateSharedRoute([third], [id]), HttpStatusCode.Created);
        var link = $"{Itineraries}/shared/{share.Reference}";
        await ExpectAsync(owner, HttpMethod.Put, $"{Mine}/{id}", HttpStatusCode.NoContent, Edit(1, 26, third, second));
        var pending = (await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{route}")).Packages.Single();
        Assert.AreEqual("pending", pending.Status);
        Assert.AreEqual(2, pending.Revision);
        Assert.AreEqual("approved", pending.ActiveVersion!.Status);
        Assert.AreEqual(1, pending.ActiveVersion.Revision);
        var before = (await GetAsync<ItineraryDetail>(visitor, $"{Public}/{route}")).Packages.Single();
        Assert.AreEqual(Name, before.Name);
        Assert.AreEqual(1, before.Revision);
        Assert.IsNull(before.ActiveVersion);
        Assert.AreEqual(48m, (await GetAsync<SharedRouteSummary>(visitor, link)).TotalPrice);
        await ExpectAsync(visitor, HttpMethod.Post, summary, HttpStatusCode.Conflict, new CreateSharedRoute([], [id], [2]));
        await ExpectAsync(editor, HttpMethod.Put, Decision(route, id), HttpStatusCode.Conflict,
            new { approve = true, revision = 1 });
        Assert.AreEqual(30m, (await SendAsync<VisitSelection>(visitor, HttpMethod.Post, summary,
            new CreateSharedRoute([], [id]))).TotalPrice);
        await ApproveAsync(editor, route, id, 2);
        var updated = await GetAsync<SharedRouteSummary>(NewClient(), link);
        Assert.AreEqual(id, updated.SelectedPackageIds.Single());
        Assert.HasCount(0, updated.SelectedExperienceIds);
        Assert.HasCount(0, updated.UnavailableExperiences);
        Assert.HasCount(0, updated.UnavailablePackages);
        Assert.AreEqual(26m, updated.TotalPrice);
        var change = new PackageChange(id, "Nuova offerta 2", 1, 2, 30, 26);
        Assert.AreEqual(change, updated.ModifiedPackages.Single());
        CollectionAssert.AreEqual(new[] { third, second }, updated.Itinerary.Packages.Single().ExperienceIds.ToArray());
        var selection = await SendAsync<VisitSelection>(visitor, HttpMethod.Post, summary,
            new CreateSharedRoute([third], [id], [1]));
        Assert.AreEqual(change, selection.ModifiedPackages.Single());
        Assert.AreEqual(26m, selection.TotalPrice);
        Assert.AreEqual(2, selection.Packages.Single().Revision);
        var newVisit = await SendAsync<VisitSelection>(visitor, HttpMethod.Post, summary, new CreateSharedRoute([], [id]));
        Assert.HasCount(0, newVisit.ModifiedPackages);
        await ExpectAsync(visitor, HttpMethod.Post, summary, HttpStatusCode.Conflict, new CreateSharedRoute([third], [id]));
        var removed = await SendAsync<VisitSelection>(visitor, HttpMethod.Post, summary, new CreateSharedRoute([first], []));
        Assert.AreEqual(25m, removed.TotalPrice);
        Assert.HasCount(0, removed.ModifiedPackages);
        var history = await HistoryAsync(owner, id);
        Assert.HasCount(2, history);
        Assert.AreEqual("approved", history[0].Outcome);
        Assert.AreEqual("approved", history[1].Outcome);
        Assert.AreEqual("archived", history[1].Package.Status);
        Assert.IsNotNull(history[1].ArchivedAt);
        Assert.IsTrue(history.All(item => item.AuthorId != Guid.Empty && !string.IsNullOrWhiteSpace(item.AuthorName)
            && item.CreatedAt != default && item.ReviewedAt >= item.CreatedAt && item.ReviewedBy.HasValue));
    }

    [TestMethod]
    public async Task RejectionKeepsTheOriginalActiveAndAllowsAnotherChangeWithoutReusingARevision()
    {
        var (editor, owner, route, _, first, second) = await PairAsync();
        var id = await ApprovedAsync(owner, editor, route, first, second);
        var path = $"{Mine}/{id}";
        await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.NoContent, Edit(1, 19, first, second));
        await ExpectAsync(editor, HttpMethod.Put, Decision(route, id), HttpStatusCode.BadRequest,
            new { approve = false, revision = 2 });
        await ExpectAsync(editor, HttpMethod.Put, Decision(route, id), HttpStatusCode.NoContent,
            new { approve = false, revision = 2, reason = "  Chiarisci il nome  " });
        var rejected = (await GetAsync<ExperiencePackage[]>(owner, Mine)).Single();
        Assert.AreEqual("Chiarisci il nome", rejected.RejectionReason);
        var notice = (await GetAsync<OperatorInbox>(owner, Inbox)).Notifications.Single(item => item.PackageId == id);
        Assert.AreEqual(2, notice.PackageRevision);
        Assert.AreEqual("rejected", notice.Outcome);
        Assert.AreEqual("Chiarisci il nome", notice.RejectionReason);
        Assert.IsNull(notice.ProposalId);
        Assert.IsFalse((await GetAsync<OperatorInbox>(await LoginAsync("economicoperator2"), Inbox))
            .Notifications.Any(item => item.PackageId == id));
        Assert.AreEqual(Name, rejected.ActiveVersion!.Name);
        var live = (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{route}")).Packages.Single();
        Assert.AreEqual(1, live.Revision);
        Assert.IsNull(live.RejectionReason);
        await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.Conflict, Edit(1, 30, first, second));
        await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.NoContent, Edit(2, 30, first, second));
        await ApproveAsync(editor, route, id, 3);
        var notices = (await GetAsync<OperatorInbox>(owner, Inbox)).Notifications.Where(item => item.PackageId == id).ToArray();
        Assert.HasCount(2, notices);
        Assert.AreEqual("approved", notices.Single(item => item.PackageRevision == 3).Outcome);
        Assert.AreEqual("Chiarisci il nome", notices.Single(item => item.PackageRevision == 2).RejectionReason);
        var visitor = NewClient();
        await ExpectAsync(visitor, HttpMethod.Post, $"{Public}/{route}/summary", HttpStatusCode.Conflict,
            new CreateSharedRoute([], [id], [2]));
        var renamed = await SendAsync<VisitSelection>(visitor, HttpMethod.Post, $"{Public}/{route}/summary",
            new CreateSharedRoute([], [id], [1]));
        Assert.AreEqual(new PackageChange(id, "Nuova offerta 3", 1, 3, 30, 30), renamed.ModifiedPackages.Single());
        var history = await HistoryAsync(owner, id);
        Assert.AreEqual("Chiarisci il nome", history[1].Package.RejectionReason);
        Assert.AreEqual("rejected", history[1].Outcome);
        Assert.HasCount(3, history);
        await ExpectAsync(owner, HttpMethod.Delete, path, HttpStatusCode.NoContent);
        Assert.HasCount(0, await GetAsync<ExperiencePackage[]>(owner, Mine));
        Assert.IsTrue((await HistoryAsync(owner, id)).All(entry => entry.DeletedAt.HasValue));
    }

    [TestMethod]
    public async Task ConcurrentEditsCreateExactlyOnePendingChangeEvenWithoutClientRevision()
    {
        var (editor, owner, route, _, first, second) = await PairAsync();
        var id = await ApprovedAsync(owner, editor, route, first, second);
        var path = $"{Mine}/{id}";
        var requests = await Task.WhenAll(RequestAsync(owner, HttpMethod.Put, path, Edit(1, 21, first, second)),
            RequestAsync(owner, HttpMethod.Put, path, Edit(1, 22, first, second)));
        using var success = requests.Single(response => response.StatusCode == HttpStatusCode.NoContent);
        using var refused = requests.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains("in attesa di approvazione", await refused.Content.ReadAsStringAsync());
        await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.Conflict, Offer(first, second));
        var history = await HistoryAsync(owner, id);
        Assert.HasCount(2, history);
        Assert.AreEqual("pending", history[0].Outcome);
        Assert.AreEqual("approved", history[1].Package.Status);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task AWithdrawalInvalidatesOnlyTheVersionsContainingThatMemberAndApprovalRepairsIt(bool withdrawOld)
    {
        var (editor, owner, route, stops, first, second) = await PairAsync();
        var third = await AddAsync(owner, editor, route, stops[0], stops[1], "Museo", 19);
        var id = await ApprovedAsync(owner, editor, route, first, second);
        var path = $"{Mine}/{id}";
        var link = await SendAsync<RouteReference>(NewClient(), HttpMethod.Post, $"{Public}/{route}/shares",
            new CreateSharedRoute([], [id]), HttpStatusCode.Created);
        var shared = $"{Itineraries}/shared/{link.Reference}";
        await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.NoContent, Edit(1, 18, second, third));
        await ExpectAsync(owner, HttpMethod.Delete, $"{Proposals}/mine/{(withdrawOld ? first : third)}", HttpStatusCode.NoContent);
        var before = await GetAsync<SharedRouteSummary>(NewClient(), shared);
        if (!withdrawOld)
        {
            Assert.AreEqual(30m, before.TotalPrice);
            await ExpectAsync(editor, HttpMethod.Put, Decision(route, id), HttpStatusCode.Conflict,
                new { approve = true, revision = 2 });
            Assert.AreEqual(30m, (await GetAsync<SharedRouteSummary>(NewClient(), shared)).TotalPrice);
            return;
        }
        Assert.AreEqual(Name, before.UnavailablePackages.Single());
        Assert.AreEqual(0m, before.TotalPrice);
        await ApproveAsync(editor, route, id, 2);
        var repaired = await GetAsync<SharedRouteSummary>(NewClient(), shared);
        Assert.AreEqual(18m, repaired.TotalPrice);
        Assert.AreEqual(id, repaired.SelectedPackageIds.Single());
        Assert.AreEqual(30m, repaired.ModifiedPackages.Single().PreviousPrice);
    }

    [TestMethod]
    public async Task RepairAfterWithdrawalRequiresFreshApprovalAndKeepsTheOriginalContentsInHistory()
    {
        var (editor, owner, route, stops, first, second) = await PairAsync();
        var id = await ApprovedAsync(owner, editor, route, first, second);
        await ExpectAsync(owner, HttpMethod.Delete, $"{Proposals}/mine/{first}", HttpStatusCode.NoContent);
        var other = await AddAsync(owner, editor, route, stops[0], stops[1], "Museo", 13);
        await ExpectAsync(owner, HttpMethod.Put, $"{Mine}/{id}", HttpStatusCode.NoContent, Edit(1, 21, second, other));
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{route}")).Packages);
        await ApproveAsync(editor, route, id, 2);
        var current = (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{route}")).Packages.Single();
        Assert.AreEqual(id, current.Id);
        Assert.AreEqual(21m, current.Price);
        await ExpectAsync(owner, HttpMethod.Put, $"{Proposals}/mine/{second}", HttpStatusCode.NoContent,
            Experience(route, stops[0], stops[1], "Nuovo nome") with { Price = 90, Revision = 1 });
        var history = await HistoryAsync(owner, id);
        Assert.IsTrue(history.All(item => item.Package.Experiences.Contains(new PackageItem(second, "Degustazione", 15))));
    }

    [TestMethod]
    public async Task LegacyPackageIdsAndAnonymousLinksSurviveStartupAndLaterApproval()
    {
        var (editor, owner, route, _, first, second) = await PairAsync();
        var id = await ApprovedAsync(owner, editor, route, first, second);
        var link = await SendAsync<RouteReference>(NewClient(), HttpMethod.Post, $"{Public}/{route}/shares",
            new CreateSharedRoute([], [id]), HttpStatusCode.Created);
        // Recreate the pre-US10 columns in the isolated integration database.
        await ExecuteAsync("""
            ALTER TABLE fyi.shared_route DROP COLUMN package_revisions;
            ALTER TABLE fyi.experience_package_item DROP COLUMN name, DROP COLUMN price;
            ALTER TABLE fyi.experience_package DROP COLUMN package_id, DROP COLUMN created_at,
                DROP COLUMN archived_at, DROP COLUMN deleted_at;
            """);
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        var initializer = new DatabaseInitializer(IntegrationSuite.Environment.Database, builder.Environment,
            builder.Configuration, NullLogger<DatabaseInitializer>.Instance);
        Assert.IsTrue(await initializer.InitializeAsync());
        await ExpectAsync(owner, HttpMethod.Put, $"{Mine}/{id}", HttpStatusCode.NoContent, Edit(1, 21, first, second));
        await ApproveAsync(editor, route, id, 2);
        Assert.IsTrue(await initializer.InitializeAsync());
        var shared = await GetAsync<SharedRouteSummary>(NewClient(), $"{Itineraries}/shared/{link.Reference}");
        Assert.AreEqual(id, shared.SelectedPackageIds.Single());
        Assert.AreEqual(21m, shared.TotalPrice);
        Assert.AreEqual(30m, shared.ModifiedPackages.Single().PreviousPrice);
    }
}
