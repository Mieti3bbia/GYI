using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;

namespace FYI.IntegrationTests;

/// <summary>US09. Use separate sessions for the owner, moderator, other operators and anonymous visitors.</summary>
[TestClass]
public sealed partial class PackageTests : ApiTest
{
    private const string Packages = "/api/packages";
    private const string Mine = Packages + "/mine";
    private const string Name = "Visita e degustazione";
    private static string Decision(Guid route, Guid package) => $"{Packages}/itinerary/{route}/{package}";
    private static object Offer(params Guid[] ids) => new { name = Name, price = 30, experienceIds = ids };

    private static async Task<Guid> AddAsync(HttpClient owner, HttpClient editor, Guid route, Guid from, Guid to,
        string name, decimal price)
    {
        var proposal = await SubmitAsync(owner, Experience(route, from, to, name) with { Price = price });
        await ReviewAsync(editor, route, proposal);
        return proposal;
    }

    private async Task<(HttpClient Editor, HttpClient Owner, Guid Route, Guid[] Stops, Guid First, Guid Second)> PairAsync()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var first = await AddAsync(owner, editor, route, stops[0], stops[1], "Visita", 25);
        var second = await AddAsync(owner, editor, route, stops[0], stops[1], "Degustazione", 15);
        return (editor, owner, route, stops, first, second);
    }

    private static async Task<Guid> CreateAsync(HttpClient owner, object offer)
    {
        var result = await SendAsync<JsonElement>(owner, HttpMethod.Post, Packages, offer, HttpStatusCode.Created);
        Assert.AreEqual("pending", result.GetProperty("status").GetString());
        return result.GetProperty("id").GetGuid();
    }

    private static Task ApproveAsync(HttpClient editor, Guid route, Guid package, int revision = 1) =>
        ExpectAsync(editor, HttpMethod.Put, Decision(route, package), HttpStatusCode.NoContent,
            new { approve = true, revision });

    [TestMethod]
    public async Task OnlyDistinctApprovedOwnedExperiencesOnOneSegmentOfOneRouteAreEligible()
    {
        var (editor, owner, route, stops, first, second) = await PairAsync();
        var otherRoute = await CreateItineraryAsync(editor, stops, open: true, publish: true, title: "Altro");
        var foreign = await AddAsync(await LoginAsync("economicoperator2"), editor, route, stops[0], stops[1], "Cena", 22);
        var different = await AddAsync(owner, editor, otherRoute, stops[0], stops[1], "Altro", 22);
        var next = await AddAsync(owner, editor, route, stops[1], stops[2], "Giardino", 22);
        var pending = await SubmitAsync(owner, Experience(route, stops[0], stops[1], "Ingresso"));
        foreach (var bad in new[] { first, foreign, different, next, pending, Guid.NewGuid() })
            await ExpectAsync(owner, HttpMethod.Post, Packages, HttpStatusCode.BadRequest, Offer(first, bad));
        await ExpectAsync(owner, HttpMethod.Post, Packages, HttpStatusCode.BadRequest, Offer(first));
        await ExpectAsync(owner, HttpMethod.Post, Packages, HttpStatusCode.BadRequest,
            new { name = "  ", price = 20, experienceIds = new[] { first, second } });
        Assert.HasCount(0, await GetAsync<ExperiencePackage[]>(owner, Mine));
        var id = await CreateAsync(owner, Offer(first, second));
        await ExpectAsync(owner, HttpMethod.Put, $"{Mine}/{id}", HttpStatusCode.BadRequest, Offer(first, foreign));
        var unchanged = (await GetAsync<ExperiencePackage[]>(owner, Mine)).Single();
        Assert.AreEqual(1, unchanged.Revision);
        CollectionAssert.AreEqual(new[] { first, second }, unchanged.ExperienceIds.ToArray());
    }

    [TestMethod]
    public async Task ClosedParticipationBlocksCreationAndApprovalButAllowsTheOwnerToCorrectAnExistingOffer()
    {
        var (editor, owner, route, _, first, second) = await PairAsync();
        var offer = Offer(first, second);
        var package = await CreateAsync(owner, offer);
        await SetParticipationAsync(editor, route, false);
        await ExpectAsync(owner, HttpMethod.Post, Packages, HttpStatusCode.Conflict, offer);
        await ExpectAsync(owner, HttpMethod.Put, $"{Mine}/{package}", HttpStatusCode.NoContent,
            new { name = Name, price = 19, experienceIds = new[] { first, second }, revision = 1 });
        await ExpectAsync(editor, HttpMethod.Put, Decision(route, package), HttpStatusCode.Conflict,
            new { approve = true, revision = 2 });
        var pending = (await GetAsync<ExperiencePackage[]>(owner, Mine)).Single();
        Assert.AreEqual("pending", pending.Status);
        Assert.AreEqual(19m, pending.Price);
        await SetParticipationAsync(editor, route, true);
        await ApproveAsync(editor, route, package, 2);
    }

    [TestMethod]
    public async Task InvalidPricesReportTheLastAllowedCentAndNeverCreateAPackage()
    {
        var (_, owner, _, _, first, second) = await PairAsync();
        var ids = new[] { first, second };
        foreach (var price in new object?[] { null, "30", "euro", 0, -1, 0.001m, 39.991m, 40, 100 })
        {
            var problem = await SendAsync<JsonElement>(owner, HttpMethod.Post, Packages,
                new { name = Name, price, experienceIds = ids }, HttpStatusCode.BadRequest);
            Assert.AreEqual(39.99m, problem.GetProperty("maximumPrice").GetDecimal());
            Assert.Contains("39,99", problem.GetProperty("errors").GetProperty("price")[0].GetString()!);
        }
        var missing = await SendAsync<JsonElement>(owner, HttpMethod.Post, Packages,
            new { name = Name, experienceIds = ids }, HttpStatusCode.BadRequest);
        Assert.AreEqual(39.99m, missing.GetProperty("maximumPrice").GetDecimal());
        await CreateAsync(owner, new { name = Name, price = 39.99m, experienceIds = ids });
        Assert.AreEqual(39.99m, (await GetAsync<ExperiencePackage[]>(owner, Mine)).Single().Price);
    }

    [TestMethod]
    public async Task FreeExperiencesCanBeIncludedButThePackageMustStillOfferAPositiveDiscount()
    {
        var (editor, owner, route, stops) = await CreateOpenRouteAsync();
        var free = await AddAsync(owner, editor, route, stops[0], stops[1], "Visita", 0);
        var cent = await AddAsync(owner, editor, route, stops[0], stops[1], "Ingresso", 0.01m);
        var problem = await SendAsync<JsonElement>(owner, HttpMethod.Post, Packages,
            Offer(free, cent), HttpStatusCode.BadRequest);
        Assert.AreEqual(0m, problem.GetProperty("maximumPrice").GetDecimal());
        var other = await AddAsync(owner, editor, route, stops[0], stops[1], "Concerto", 0.01m);
        await CreateAsync(owner, new { name = Name, price = 0.01m, experienceIds = new[] { free, cent, other } });
        Assert.AreEqual(0.02m, (await GetAsync<ExperiencePackage[]>(owner, Mine)).Single().IndividualTotal);
    }

    [TestMethod]
    public async Task OnlyTheOwnerCanEditOrDeleteAndOnlyTheResponsibleEditorCanModerateTheCurrentVersion()
    {
        var (editor, owner, route, _, first, second) = await PairAsync();
        var offer = Offer(first, second);
        var id = await CreateAsync(owner, offer);
        var other = await LoginAsync("economicoperator2");
        Assert.HasCount(0, await GetAsync<ExperiencePackage[]>(other, Mine));
        await ExpectAsync(other, HttpMethod.Put, $"{Mine}/{id}", HttpStatusCode.NotFound, offer);
        await ExpectAsync(other, HttpMethod.Delete, $"{Mine}/{id}", HttpStatusCode.NotFound);
        var path = Decision(route, id);
        await ExpectAsync(await LoginAsync("editor2"), HttpMethod.Put, path, HttpStatusCode.NotFound, new { approve = true });
        await ExpectAsync(owner, HttpMethod.Put, path, HttpStatusCode.Forbidden, new { approve = true });
        var review = (await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{route}")).Packages.Single();
        Assert.AreEqual("pending", review.Status);
        Assert.AreEqual(40m, review.IndividualTotal);
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.BadRequest, new { approve = false });
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.NoContent, new { approve = false, reason = "Correggi" });
        Assert.AreEqual("Correggi", (await GetAsync<ExperiencePackage[]>(owner, Mine)).Single().RejectionReason);
        await ExpectAsync(owner, HttpMethod.Put, $"{Mine}/{id}", HttpStatusCode.NoContent,
            new { name = "Nuova offerta", price = 22, revision = 1, experienceIds = new[] { second, first } });
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.Conflict, new { approve = true, revision = 1 });
        await ApproveAsync(editor, route, id, 2);
        var visible = (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{route}")).Packages.Single();
        Assert.AreEqual("Nuova offerta", visible.Name);
        Assert.IsNull(visible.OperatorName);
        Assert.IsNull(visible.RejectionReason);
        await ExpectAsync(owner, HttpMethod.Delete, $"{Mine}/{id}", HttpStatusCode.NoContent);
        var detail = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{route}");
        Assert.HasCount(0, detail.Packages);
        Assert.HasCount(2, detail.Variants);
    }

    [TestMethod]
    public async Task SelectionCountsOnePriceListsMembersAndPreventsOverlappingChoicesOnSummaryAndShare()
    {
        var (editor, owner, route, stops, first, second) = await PairAsync();
        var extra = await AddAsync(owner, editor, route, stops[0], stops[1], "Pranzo", 12.30m);
        var id = await CreateAsync(owner, Offer(second, first));
        var tourist = NewClient();
        var path = $"{Public}/{route}/summary";
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(tourist, $"{Public}/{route}")).Packages);
        await ExpectAsync(tourist, HttpMethod.Post, path, HttpStatusCode.Conflict, new { packageIds = new[] { id } });
        await ApproveAsync(editor, route, id);
        var overlapping = await CreateAsync(owner, Offer(extra, first));
        await ApproveAsync(editor, route, overlapping);
        await SetParticipationAsync(editor, route, false);
        foreach (var endpoint in new[] { path, $"{Public}/{route}/shares" })
        {
            await ExpectAsync(tourist, HttpMethod.Post, endpoint, HttpStatusCode.Conflict, new CreateSharedRoute([first], [id]));
            await ExpectAsync(tourist, HttpMethod.Post, endpoint, HttpStatusCode.Conflict, new CreateSharedRoute([], [id, overlapping]));
            await ExpectAsync(tourist, HttpMethod.Post, endpoint, HttpStatusCode.BadRequest, new CreateSharedRoute([], [id, id]));
        }
        var summary = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, path, new CreateSharedRoute([extra], [id]));
        Assert.AreEqual(42.30m, summary.TotalPrice);
        Assert.AreEqual(extra, summary.Experiences.Single().Id);
        CollectionAssert.AreEqual(new[] { second, first }, summary.Packages.Single().ExperienceIds.ToArray());
        var deselected = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, path, new CreateSharedRoute([first], []));
        Assert.AreEqual(25m, deselected.TotalPrice);
        Assert.HasCount(0, deselected.Packages);
    }

    [TestMethod]
    public async Task MemberRatingsAreLiveOnSharedRoutesWithoutChangingTheOfferOrExposingComments()
    {
        var (editor, owner, route, stops, first, second) = await PairAsync();
        var id = await CreateAsync(owner, Offer(second, first));
        await ApproveAsync(editor, route, id);
        var selection = new CreateSharedRoute([], [id]);
        var share = await SendAsync<RouteReference>(NewClient(), HttpMethod.Post, $"{Public}/{route}/shares",
            selection, HttpStatusCode.Created);
        var tourist = NewClient();
        await ExpectAsync(tourist, HttpMethod.Put, $"{Proposals}/{first}/ratings/mine", HttpStatusCode.NoContent,
            new { score = 4, comment = "Commento nel pannello" });
        await ExpectAsync(tourist, HttpMethod.Put, $"{Proposals}/{id}/ratings/mine", HttpStatusCode.NotFound,
            new { score = 5 });

        await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{route}/segments/{stops[0]}/{stops[1]}/ranking",
            HttpStatusCode.NoContent, new { enabled = true });
        var catalog = await GetAsync<ItineraryDetail>(tourist, $"{Public}/{route}");
        var preview = await SendAsync<VisitSelection>(tourist, HttpMethod.Post, $"{Public}/{route}/summary", selection);
        var json = await NewClient().GetStringAsync($"{Itineraries}/shared/{share.Reference}");
        Assert.DoesNotContain("Commento nel pannello", json);
        var link = JsonSerializer.Deserialize<SharedRouteSummary>(json, JsonSerializerOptions.Web)!;
        Assert.AreEqual(30m, link.TotalPrice);
        Assert.HasCount(0, link.ModifiedPackages);
        Assert.AreEqual(4m, link.Itinerary.Variants.Single(x => x.Id == first).AverageScore);
        foreach (var package in new[] { catalog.Packages.Single(), preview.Packages.Single(), link.Itinerary.Packages.Single() })
        {
            Assert.AreEqual(1, package.Revision);
            CollectionAssert.AreEqual(new[] { second, first }, package.ExperienceIds.ToArray());
            Assert.AreEqual(2, package.Experiences[0].Position);
            Assert.AreEqual(1, package.Experiences[1].Position);
            Assert.AreEqual(0, package.Experiences[0].RatingCount);
            Assert.IsNull(package.Experiences[0].AverageScore);
            Assert.AreEqual(1, package.Experiences[1].RatingCount);
            Assert.AreEqual(4m, package.Experiences[1].AverageScore);
        }
    }

    [TestMethod]
    public async Task MemberCancellationDeadlineChangesAreLiveAndDoNotInvalidateThePackage()
    {
        var (editor, owner, route, _, first, second) = await PairAsync();
        var id = await CreateAsync(owner, Offer(second, first));
        await ApproveAsync(editor, route, id);
        var selection = new CreateSharedRoute([], [id]);
        var share = await SendAsync<RouteReference>(NewClient(), HttpMethod.Post, $"{Public}/{route}/shares",
            selection, HttpStatusCode.Created);
        await ExpectAsync(owner, HttpMethod.Put, $"{Proposals}/mine/{first}/cancellation-deadline",
            HttpStatusCode.NoContent, new { cancellationDeadlineHours = 24 });
        var summary = await SendAsync<VisitSelection>(NewClient(), HttpMethod.Post, $"{Public}/{route}/summary", selection);
        var link = await GetAsync<SharedRouteSummary>(NewClient(), $"{Itineraries}/shared/{share.Reference}");
        Assert.AreEqual(30m, summary.TotalPrice);
        Assert.AreEqual(30m, link.TotalPrice);
        Assert.AreEqual(id, link.SelectedPackageIds.Single());
        Assert.HasCount(0, link.ModifiedPackages);
        foreach (var package in new[] { summary.Packages.Single(), link.Itinerary.Packages.Single() })
        {
            Assert.AreEqual("approved", package.Status);
            Assert.AreEqual(1, package.Revision);
            CollectionAssert.AreEqual(new int?[] { null, 24 },
                package.Experiences.Select(item => item.CancellationDeadlineHours).ToArray());
        }
    }

    [TestMethod]
    public async Task RemovingAMemberInvalidatesAPackageAwaitingReview()
    {
        var (editor, owner, route, _, first, second) = await PairAsync();
        var id = await CreateAsync(owner, Offer(first, second));
        await ExpectAsync(editor, HttpMethod.Delete, ReviewPath(route, second), HttpStatusCode.NoContent);
        await ExpectAsync(editor, HttpMethod.Put, Decision(route, id), HttpStatusCode.Conflict,
            new { approve = true, revision = 1 });
        Assert.AreEqual("unavailable", (await GetAsync<ExperiencePackage[]>(owner, Mine)).Single().Status);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{route}")).Packages);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task WithdrawalOrRevisionDisablesTheOfferAndFlagsSavedSelectionsUntilUpdatedAndApproved(bool withdraw)
    {
        var (editor, owner, route, stops, first, second) = await PairAsync();
        var extra = await AddAsync(owner, editor, route, stops[1], stops[2], "Cena", 10);
        var id = await CreateAsync(owner, Offer(first, second));
        await ApproveAsync(editor, route, id);
        var tourist = NewClient();
        var share = await SendAsync<RouteReference>(tourist, HttpMethod.Post, $"{Public}/{route}/shares",
            new CreateSharedRoute([extra], [id]), HttpStatusCode.Created);
        var link = $"{Itineraries}/shared/{share.Reference}";
        var before = await GetAsync<SharedRouteSummary>(tourist, link);
        Assert.AreEqual(40m, before.TotalPrice);
        Assert.AreEqual(id, before.SelectedPackageIds.Single());
        if (withdraw)
            await ExpectAsync(owner, HttpMethod.Delete, $"{Proposals}/mine/{first}", HttpStatusCode.NoContent);
        else
            await ExpectAsync(owner, HttpMethod.Put, $"{Proposals}/mine/{first}", HttpStatusCode.NoContent,
                Experience(route, stops[0], stops[1], "Modifica privata") with { Price = 26, Revision = 1 });
        var missing = await GetAsync<SharedRouteSummary>(NewClient(), link);
        Assert.AreEqual(10m, missing.TotalPrice);
        Assert.AreEqual(Name, missing.UnavailablePackages.Single());
        Assert.HasCount(0, missing.SelectedPackageIds);
        Assert.HasCount(0, missing.Itinerary.Packages);
        Assert.DoesNotContain("Modifica privata", JsonSerializer.Serialize(missing));
        Assert.AreEqual("unavailable", (await GetAsync<ExperiencePackage[]>(owner, Mine)).Single().Status);
        await ExpectAsync(tourist, HttpMethod.Post, $"{Public}/{route}/summary", HttpStatusCode.Conflict,
            new CreateSharedRoute([], [id]));
        if (withdraw) return;
        await ReviewAsync(editor, route, first, revision: 2);
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(tourist, $"{Public}/{route}")).Packages);
        await ExpectAsync(owner, HttpMethod.Put, $"{Mine}/{id}", HttpStatusCode.NoContent, Offer(first, second));
        Assert.HasCount(0, (await GetAsync<ItineraryDetail>(tourist, $"{Public}/{route}")).Packages);
        await ApproveAsync(editor, route, id, 2);
        Assert.AreEqual(40m, (await GetAsync<SharedRouteSummary>(tourist, link)).TotalPrice);
    }
}
