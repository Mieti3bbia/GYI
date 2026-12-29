using System.Net;
using System.Text.Json;
using FYI.Controllers;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Npgsql;

namespace FYI.IntegrationTests;

/// <summary>Exercises theme validation and label round trips between drafts, storage and public listings.</summary>
[TestClass]
public sealed class ItineraryThemeTests : ApiTest
{
    [TestMethod]
    public async Task AllTwentyLabelsRoundTripThroughTheDraftAndThePublicCatalog()
    {
        string[] labels = [
            "Culinario", "Religioso", "Naturalistico", "Storico", "Artistico", "Architettonico",
            "Archeologico", "Letterario", "Enologico", "Musicale", "Cinematografico", "Sportivo",
            "Escursionistico", "Cicloturistico", "Paesaggistico", "Medievale", "Folcloristico",
            "Artigianale", "Scientifico", "Termale e benessere"
        ];
        CollectionAssert.AreEqual(labels, ItineraryThemes.Labels.ToArray());
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops);
        foreach (var label in labels)
        {
            var body = new { Editorial.Title, theme = label, Editorial.Description, Editorial.GeographicArea,
                stops = Selection(stops) };
            await ExpectAsync(editor, HttpMethod.Put, $"{Itineraries}/{id}", HttpStatusCode.NoContent, body);
            var detail = await GetAsync<JsonElement>(editor, $"{Itineraries}/{id}");
            Assert.AreEqual(label, detail.GetProperty("theme").GetString());
        }

        await PublishAsync(editor, id);
        var tourist = NewClient();
        var listing = (await GetAsync<JsonElement[]>(tourist, Public + "?theme=termale%20e%20benessere")).Single();
        Assert.AreEqual("Termale e benessere", listing.GetProperty("theme").GetString());
        var published = await GetAsync<ItineraryDetail>(tourist, $"{Public}/{id}");
        Assert.AreEqual(ItineraryTheme.TermaleEBenessere, published.Theme);
    }

    [TestMethod]
    public async Task ArchivedFreeTextCannotBeReusedAsAThemeOrReadInTheCatalog()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops);
        await ExecuteAsync("UPDATE fyi.itinerary SET theme = NULL, legacy_theme = 'Vecchio valore' WHERE id = @id",
            ("id", id));
        var error = await Assert.ThrowsExactlyAsync<PostgresException>(() =>
            ExecuteAsync("UPDATE fyi.itinerary SET theme = legacy_theme WHERE id = @id", ("id", id)));
        Assert.AreEqual(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
        var path = $"{Itineraries}/{id}";
        var draft = await GetAsync<JsonElement>(editor, path);
        Assert.AreEqual(JsonValueKind.Null, draft.GetProperty("theme").ValueKind);
        Assert.DoesNotContain("Vecchio valore", draft.GetRawText());

        var update = new UpdateDraft(Editorial.Title, ItineraryTheme.Storico, Editorial.Description,
            Editorial.GeographicArea, Selection(stops));
        await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.NoContent, update);
        await PublishAsync(editor, id);
        var tourist = NewClient();
        Assert.HasCount(0, await GetAsync<ItineraryListing[]>(tourist, Public + "?theme=Vecchio%20valore"));
        Assert.AreEqual(ItineraryTheme.Storico, (await GetAsync<ItineraryListing[]>(tourist, Public)).Single().Theme);
        Assert.AreEqual("Vecchio valore", await ScalarAsync<string>(
            "SELECT legacy_theme FROM fyi.itinerary WHERE id = @id", ("id", id)));
    }

    [TestMethod]
    public async Task FreeTextNumbersAndCombinedLabelsAreRejectedBeforeAnyWrite()
    {
        var editor = await LoginAsync();
        var stops = await CreateStopsAsync(editor);
        var id = await CreateItineraryAsync(editor, stops);
        var path = $"{Itineraries}/{id}";
        var selected = Selection(stops);
        foreach (var theme in new object[] { "Diverso", "", "1", 1, "Storico, Artistico", "TermaleEBenessere" })
        {
            var invalid = new { title = "Altro", theme, Editorial.Description, Editorial.GeographicArea,
                stops = selected };
            await ExpectAsync(editor, HttpMethod.Post, Itineraries, HttpStatusCode.BadRequest, invalid);
            await ExpectAsync(editor, HttpMethod.Put, path, HttpStatusCode.BadRequest, invalid);
        }
        await PublishAsync(editor, id);
        var fields = new { Editorial.Title, theme = "Testo libero", Editorial.Description, Editorial.GeographicArea };
        await ExpectAsync(editor, HttpMethod.Put, path + "/revision", HttpStatusCode.BadRequest,
            new { stops = selected, fields });
        var route = (await GetAsync<ItineraryListing[]>(NewClient(), Public)).Single();
        Assert.AreEqual(Editorial.Theme, route.Theme);
        Assert.HasCount(1, await GetAsync<ItinerarySummary[]>(editor, Itineraries + "/mine"));
    }
}
