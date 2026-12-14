using System.Net;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;

namespace FYI.IntegrationTests;

/// <summary>US23 public catalog filters, previews and publication boundaries.</summary>
[TestClass]
public sealed class ItinerarySearchTests : ApiTest
{
    [TestMethod]
    public async Task AnonymousSearchCombinesAllWordsAcrossFieldsWithTheExactTheme()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var tourist = NewClient();
        var description = "Cammina " + new string('a', 180) + " tra le sculture";
        var art = await PublishRoute(editor, stops, "Borghi del mare", ItineraryTheme.Artistico, description);
        var nature = await PublishRoute(editor, stops, "Costa verde", ItineraryTheme.Naturalistico, "Sculture tra i borghi");
        await PublishRoute(editor, stops, "Altri borghi", ItineraryTheme.Artistico, "Una passeggiata");

        var both = await GetAsync<ItineraryListing[]>(tourist, Public + "?q=%20BoRgHi%20%20SCULTURE%09");
        CollectionAssert.AreEquivalent(new[] { art, nature }, both.Select(i => i.Id).ToArray());
        var item = (await GetAsync<ItineraryListing[]>(tourist, Public + "?q=scULTURE%20borghi&theme=%20aRtiStIcO%20")).Single();
        Assert.AreEqual(art, item.Id);
        Assert.AreEqual("Borghi del mare", item.Title);
        Assert.AreEqual(ItineraryTheme.Artistico, item.Theme);
        Assert.AreEqual(ItineraryStatus.Confirmed, item.Status);
        Assert.AreEqual(description[..159] + "…", item.Description);
        Assert.HasCount(0, await GetAsync<ItineraryListing[]>(tourist, Public + "?q=mare&theme=Naturalistico"));
        Assert.HasCount(0, await GetAsync<ItineraryListing[]>(tourist, Public + "?theme=Art"));
        Assert.HasCount(0, await GetAsync<ItineraryListing[]>(tourist, Public + "?q=inesistente"));
    }

    [TestMethod]
    public async Task EmptySearchReturnsAllPublishedRoutesOrOnlyTheSelectedTheme()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var tourist = NewClient();
        var first = await PublishRoute(editor, stops, "Arte e cultura", ItineraryTheme.Artistico, "Passeggiata nei musei");
        await PublishRoute(editor, stops, "Foreste", ItineraryTheme.Naturalistico, "Sentiero nel bosco");

        var routes = await GetAsync<ItineraryListing[]>(tourist, Public);
        Assert.HasCount(2, routes);
        CollectionAssert.AreEqual(routes, await GetAsync<ItineraryListing[]>(tourist, Public + "?q=%20%20&theme="));
        var art = (await GetAsync<ItineraryListing[]>(tourist, Public + "?theme=Artistico")).Single();
        Assert.AreEqual(first, art.Id);
        Assert.AreEqual("Passeggiata nei musei", art.Description);
    }

    [TestMethod]
    public async Task DraftsAndWithdrawnItinerariesNeverAppearAndSearchTermsAreLiteral()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var tourist = NewClient();
        var published = await PublishRoute(editor, stops, "Centro", ItineraryTheme.Artistico, "Mostra 100% gratuita");
        await CreateItineraryAsync(editor, stops, title: "Centro in bozza");
        var withdrawn = await PublishRoute(editor, stops, "Centro storico", ItineraryTheme.Artistico, "Mostra");
        await ExecuteAsync("UPDATE fyi.itinerary SET status='withdrawn' WHERE id=@id", ("id", withdrawn));
        foreach (var filter in new[] { "", "?q=centro", "?theme=Artistico", "?q=centro&theme=Artistico", "?q=%25" })
        {
            var match = (await GetAsync<ItineraryListing[]>(tourist, Public + filter)).Single();
            Assert.AreEqual(published, match.Id);
        }
        Assert.HasCount(0, await GetAsync<ItineraryListing[]>(tourist, Public + "?q=_"));
        Assert.HasCount(0, await GetAsync<ItineraryListing[]>(tourist, Public + "?q=storico"));
    }

    private static async Task<Guid> PublishRoute(HttpClient editor, Guid[] stops, string title,
        ItineraryTheme theme, string description)
    {
        var draft = Draft(stops, title: title) with { Theme = theme, Description = description };
        var item = await SendAsync<ItinerarySummary>(editor, HttpMethod.Post, Itineraries, draft, HttpStatusCode.Created);
        await PublishAsync(editor, item.Id);
        return item.Id;
    }
}
