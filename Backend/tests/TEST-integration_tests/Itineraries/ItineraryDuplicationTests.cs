using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.IntegrationTests;

/// <summary>US21 through the editor API and PostgreSQL, including source ownership and independent drafts.</summary>
[TestClass]
public sealed class ItineraryDuplicationTests : ApiTest
{
    /// <summary>
    /// Both source states can provide the initial fields and visit order. Private stops are copied, and an
    /// open source never carries its participation, pending proposals, or approved experiences to the new draft.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task OwnedRouteCanBeCopiedToAClosedDraft(bool published)
    {
        var editor = await LoginAsync();
        var catalog = await CreateStopsAsync(editor);
        var inlineInput = StopInput(8) with
        {
            Price = 4.25m, SourceUrl = "https://example.com/stop", CoverImageUrl = "https://example.com/stop.jpg",
            WeekSchedule = new Dictionary<DayOfWeek, Stop.TimeLapse>
            {
                [DayOfWeek.Monday] = new(new TimeOnly(9, 15), new TimeOnly(17, 30))
            }
        };
        var originalDraft = Draft([], open: true) with
        {
            StopIds = null,
            Stops = [new(catalog[1], null), new(null, inlineInput), new(catalog[0], null)]
        };
        var original = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            originalDraft, HttpStatusCode.Created);
        var originalPath = $"{Itineraries}/{original.Id}";
        var source = await GetAsync<ItineraryDetail>(editor, originalPath);
        var privateId = source.Stops[1].Id;
        // Historical fixed stops may lack a province that today's manual form requires.
        await ExecuteAsync("UPDATE fyi.stop SET province = NULL WHERE id = @id", ("id", privateId));
        if (published)
        {
            await PublishAsync(editor, original.Id);
            var economicOperator = await LoginAsync("economicoperator");
            var approved = await SubmitAsync(economicOperator, Experience(original.Id, catalog[1], privateId));
            await ReviewAsync(editor, original.Id, approved);
            await SubmitAsync(economicOperator, Experience(original.Id, privateId, catalog[0], "Visita guidata"));
        }

        using var created = await RequestAsync(editor, HttpMethod.Post, Itineraries, CopyOf(source));
        await AssertStatusAsync(created, HttpStatusCode.Created);
        var summary = (await created.Content.ReadFromJsonAsync<ItinerarySummary>())!;
        var copy = await GetAsync<ItineraryDetail>(editor, created.Headers.Location!.ToString());

        Assert.AreEqual(summary.Id, copy.Id);
        Assert.AreNotEqual(original.Id, copy.Id);
        Assert.AreEqual(ItineraryStatus.Pending, copy.Status);
        Assert.AreEqual(original.Title + " (copia)", copy.Title);
        Assert.AreEqual(source.Theme, copy.Theme);
        Assert.AreEqual(source.Description, copy.Description);
        Assert.AreEqual(source.GeographicArea, copy.GeographicArea);
        Assert.IsFalse(copy.AcceptsEconomicStops);
        Assert.HasCount(0, copy.Proposals!);
        Assert.HasCount(0, copy.Variants);
        var copiedStop = copy.Stops[1];
        CollectionAssert.AreEqual(new[] { catalog[1], copiedStop.Id, catalog[0] },
            copy.Stops.Select(stop => stop.Id).ToArray());
        Assert.AreNotEqual(privateId, copiedStop.Id);
        Assert.AreEqual(inlineInput.Name, copiedStop.Name);
        Assert.AreEqual(inlineInput.Description, copiedStop.Description);
        Assert.AreEqual(inlineInput.Latitude, copiedStop.Latitude);
        Assert.AreEqual(inlineInput.Longitude, copiedStop.Longitude);
        Assert.AreEqual(inlineInput.Cap, copiedStop.Cap);
        Assert.AreEqual(inlineInput.Price, copiedStop.Price);
        Assert.AreEqual(inlineInput.Municipality, copiedStop.Municipality);
        Assert.AreEqual(inlineInput.SourceUrl, copiedStop.SourceUrl);
        Assert.AreEqual(inlineInput.CoverImageUrl, copiedStop.CoverImageUrl);
        Assert.IsNull(copiedStop.Province);
        var sourceSchedule = source.Stops[1].WeekSchedule;
        var copiedSchedule = copiedStop.WeekSchedule;
        Assert.IsNotNull(sourceSchedule);
        Assert.AreEqual(new TimeOnly(9, 15), sourceSchedule[DayOfWeek.Monday].Open);
        Assert.AreEqual(new TimeOnly(17, 30), sourceSchedule[DayOfWeek.Monday].Close);
        Assert.IsNotNull(copiedSchedule);
        Assert.HasCount(1, copiedSchedule);
        Assert.AreEqual(new TimeOnly(9, 15), copiedSchedule[DayOfWeek.Monday].Open);
        Assert.AreEqual(new TimeOnly(17, 30), copiedSchedule[DayOfWeek.Monday].Close);

        var keptOriginal = await GetAsync<ItineraryDetail>(editor, originalPath);
        Assert.AreEqual(published ? ItineraryStatus.Confirmed : ItineraryStatus.Pending, keptOriginal.Status);
        Assert.IsTrue(keptOriginal.AcceptsEconomicStops);
        Assert.HasCount(published ? 2 : 0, keptOriginal.Proposals!);
        Assert.HasCount(2, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
        await ExpectAsync(NewClient(), HttpMethod.Get, $"{Public}/{copy.Id}", HttpStatusCode.NotFound);
        if (published)
        {
            var publicOriginal = await GetAsync<ItineraryDetail>(NewClient(), $"{Public}/{original.Id}");
            Assert.HasCount(1, publicOriginal.Variants);
        }
    }

    /// <summary>Edits the prefilled form, then changes and deletes the original without affecting the copy.</summary>
    [TestMethod]
    public async Task EditedCopyAndOriginalKeepIndependentFieldsAndStops()
    {
        var editor = await LoginAsync();
        var catalog = await CreateStopsAsync(editor);
        var original = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            Draft([]) with
            {
                StopIds = null,
                Stops = [new(catalog[0], null), new(null, StopInput(5)), new(catalog[1], null)]
            }, HttpStatusCode.Created);
        var originalPath = $"{Itineraries}/{original.Id}";
        var source = await GetAsync<ItineraryDetail>(editor, originalPath);
        var privateId = source.Stops[1].Id;
        var copyInput = CopyOf(source) with
        {
            Title = "Borghi (copia di primavera)",
            Theme = ItineraryTheme.Storico,
            StopIds = null,
            Stops = [new(catalog[1], StopInput(6)), new(privateId, null)]
        };
        var copy = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            copyInput, HttpStatusCode.Created);
        var copyPath = $"{Itineraries}/{copy.Id}";
        var copyDetail = await GetAsync<ItineraryDetail>(editor, copyPath);
        Assert.AreEqual(copyInput.Title, copyDetail.Title);
        Assert.AreEqual(copyInput.Theme, copyDetail.Theme);
        CollectionAssert.AreEqual(new[] { StopInput(6).Name, StopInput(5).Name },
            copyDetail.Stops.Select(stop => stop.Name).ToArray());

        var copyOrder = copyDetail.Stops.Select(stop => stop.Id).Reverse().ToArray();
        await ExpectAsync(editor, HttpMethod.Put, copyPath, HttpStatusCode.NoContent,
            new UpdateDraft(copy.Title, copyDetail.Theme, "Descrizione della copia", copyDetail.GeographicArea,
                Selection(copyOrder)));
        var unchanged = await GetAsync<ItineraryDetail>(editor, originalPath);
        Assert.AreEqual(source.Theme, unchanged.Theme);
        Assert.AreEqual(source.Description, unchanged.Description);
        CollectionAssert.AreEqual(new[] { catalog[0], privateId, catalog[1] },
            unchanged.Stops.Select(stop => stop.Id).ToArray());

        await ExpectAsync(editor, HttpMethod.Put, originalPath, HttpStatusCode.NoContent,
            new UpdateDraft(original.Title, source.Theme, "Descrizione dell’originale", source.GeographicArea,
                [new(catalog[0], null), new(privateId, StopInput(7))]));
        await ExpectAsync(editor, HttpMethod.Delete, originalPath, HttpStatusCode.NoContent);

        var keptCopy = await GetAsync<ItineraryDetail>(editor, copyPath);
        Assert.AreEqual("Descrizione della copia", keptCopy.Description);
        CollectionAssert.AreEqual(copyOrder, keptCopy.Stops.Select(stop => stop.Id).ToArray());
        CollectionAssert.AreEqual(new[] { StopInput(5).Name, StopInput(6).Name },
            keptCopy.Stops.Select(stop => stop.Name).ToArray());
    }

    /// <summary>A second editor cannot copy either state, even when the published route is publicly readable.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ASecondEditorCannotDuplicateSomeoneElsesItinerary(bool published)
    {
        var editor = await LoginAsync();
        var other = await LoginAsync("editor2");
        var stops = await CreateStopsAsync(editor);
        var original = await CreateItineraryAsync(editor, stops, publish: published);
        var source = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{original}");
        if (published)
            await ExpectAsync(other, HttpMethod.Get, $"{Public}/{original}", HttpStatusCode.OK);

        await AssertUnavailableAsync(other, CopyOf(source));

        Assert.HasCount(0, await GetAsync<ItinerarySummary[]>(other, Itineraries + "/mine"));
        Assert.HasCount(1, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
    }

    /// <summary>Revalidates the source at save time, including deletion after the editor loaded the form.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AnAbsentOriginalDoesNotCreateACopy(bool deletedAfterPreview)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var input = Draft(stops, title: Editorial.Title + " (copia)") with { SourceItineraryId = Guid.NewGuid() };
        if (deletedAfterPreview)
        {
            var id = await CreateItineraryAsync(editor, stops);
            var source = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{id}");
            input = CopyOf(source);
            await ExpectAsync(editor, HttpMethod.Delete, $"{Itineraries}/{id}", HttpStatusCode.NoContent);
        }

        await AssertUnavailableAsync(editor, input);

        Assert.HasCount(0, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
    }

    /// <summary>Rejects a private stop belonging to a route other than the verified source and rolls back creation.</summary>
    [TestMethod]
    public async Task CopyCannotUsePrivateStopsFromAnotherItinerary()
    {
        var editor = await LoginAsync();
        var catalog = await CreateStopsAsync(editor);
        var source = await CreateItineraryAsync(editor, catalog);
        var other = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            Draft([], title: "Altro itinerario") with
            {
                StopIds = null,
                Stops = [new(catalog[0], null), new(null, StopInput(5))]
            }, HttpStatusCode.Created);
        var otherDetail = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{other.Id}");
        var input = Draft([catalog[0], otherDetail.Stops[1].Id], title: Editorial.Title + " (copia)")
            with { SourceItineraryId = source };

        var error = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries, input, HttpStatusCode.BadRequest);

        HasError(error, "stopIds");
        Assert.HasCount(2, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
    }

    /// <summary>Rejects a duplicate even when copying creates a new ID for a private stop.</summary>
    [TestMethod]
    public async Task PrivateStopCopiesStillCountAsTheSameVisit()
    {
        var editor = await LoginAsync();
        var catalog = await CreateStopsAsync(editor);
        var original = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            Draft([]) with
            {
                StopIds = null,
                Stops = [new(catalog[0], null), new(null, StopInput(8))]
            }, HttpStatusCode.Created);
        var source = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{original.Id}");

        var error = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries,
            CopyOf(source) with { Title = source.Title }, HttpStatusCode.Conflict);

        StringAssert.Contains(error.GetProperty("detail").GetString(), "nello stesso ordine");
        Assert.HasCount(1, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
        Assert.AreEqual(1L, await ScalarAsync<long>("SELECT count(*) FROM fyi.stop WHERE draft_itinerary_id IS NOT NULL"));
    }

    /// <summary>Keeps a copied route in draft when its only distinguishing title text is an automatic suffix.</summary>
    [TestMethod]
    [DataRow(" (copia)")]
    [DataRow(" (copia 2)")]
    [DataRow(" (copia) (copia 2)")]
    public async Task AutomaticCopySuffixCannotPublishADuplicate(string suffix)
    {
        var editor = await LoginAsync();
        var original = await CreateItineraryAsync(editor, await CreateStopsAsync(editor), publish: true);
        var source = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{original}");
        var copy = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            CopyOf(source) with { Title = source.Title + suffix }, HttpStatusCode.Created);

        var problem = await SendAsync<JsonElement>(editor, HttpMethod.Put,
            $"{Itineraries}/{copy.Id}/confirm", expected: HttpStatusCode.Conflict);

        StringAssert.Contains(problem.GetProperty("detail").GetString(), "nello stesso ordine");
        var draft = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{copy.Id}");
        Assert.AreEqual(ItineraryStatus.Pending, draft.Status);
        Assert.AreEqual(original, (await GetAsync<ItinerarySummary[]>(NewClient(), Public)).Single().Id);
    }

    /// <summary>Publishes the copy when the editor gives it a new title or changes the visit order.</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ACopyWithANewTitleOrVisitOrderCanBePublished(bool reorder)
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var original = await CreateItineraryAsync(editor, stops, publish: true);
        var source = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{original}");
        var input = reorder
            ? CopyOf(source) with { StopIds = stops.Reverse().ToArray() }
            : CopyOf(source) with { Title = "Borghi in primavera" };
        var copy = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            input, HttpStatusCode.Created);

        await PublishAsync(editor, copy.Id);

        Assert.HasCount(2, await GetAsync<ItinerarySummary[]>(NewClient(), Public));
    }

    /// <summary>Allows one of two equivalent drafts to become public when both are confirmed concurrently.</summary>
    [TestMethod]
    public async Task ConcurrentConfirmationsPublishOnlyOneEquivalentRoute()
    {
        var editor = await LoginAsync();
        var original = await CreateItineraryAsync(editor, await CreateStopsAsync(editor));
        var source = await GetAsync<ItineraryDetail>(editor, $"{Itineraries}/{original}");
        var copy = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries,
            CopyOf(source), HttpStatusCode.Created);

        var confirmOriginal = RequestAsync(editor, HttpMethod.Put, $"{Itineraries}/{original}/confirm");
        var confirmCopy = RequestAsync(editor, HttpMethod.Put, $"{Itineraries}/{copy.Id}/confirm");
        using var originalResult = await confirmOriginal;
        using var copyResult = await confirmCopy;

        CollectionAssert.AreEquivalent(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict },
            new[] { originalResult.StatusCode, copyResult.StatusCode });
        Assert.HasCount(1, await GetAsync<ItinerarySummary[]>(NewClient(), Public));
    }

    /// <summary>Sends the fields and stop IDs the editor sees after loading the source into the form.</summary>
    private static CreateDraft CopyOf(ItineraryDetail source) =>
        new(source.Title + " (copia)", source.Theme, source.Description, source.GeographicArea,
            source.Stops.Select(stop => stop.Id).ToArray(), null, new(true), source.Id);

    /// <summary>Requires the same explanatory response for inaccessible and missing originals.</summary>
    private static async Task AssertUnavailableAsync(HttpClient editor, CreateDraft input)
    {
        var error = await SendAsync<JsonElement>(editor, HttpMethod.Post, Itineraries, input, HttpStatusCode.NotFound);
        Assert.AreEqual("L’itinerario originale non esiste più o non è accessibile.", error.GetProperty("detail").GetString());
    }
}
