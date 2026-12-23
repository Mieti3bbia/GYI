using System.Text.Json;
using System.Text.Json.Serialization;

namespace GYI.src.enumerations;

/// <summary>Supported itinerary themes, in the order offered to editors and visitors.</summary>
[JsonConverter(typeof(ItineraryThemeConverter))]
public enum ItineraryTheme
{
    Culinario = 1,
    Religioso,
    Naturalistico,
    Storico,
    Artistico,
    Architettonico,
    Archeologico,
    Letterario,
    Enologico,
    Musicale,
    Cinematografico,
    Sportivo,
    Escursionistico,
    Cicloturistico,
    Paesaggistico,
    Medievale,
    Folcloristico,
    Artigianale,
    Scientifico,
    TermaleEBenessere
}

/// <summary>The API and PostgreSQL use the same human-readable labels, including spaces.</summary>
public static class ItineraryThemes
{
    private static readonly Dictionary<string, ItineraryTheme> ByLabel =
        Enum.GetValues<ItineraryTheme>().ToDictionary(theme => theme.Label(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Canonical names used when initializing the database lookup table.</summary>
    public static IEnumerable<string> Labels => ByLabel.Keys;

    /// <summary>Returns the public spelling shared by the API, stored value and search filter.</summary>
    public static string Label(this ItineraryTheme theme) =>
        theme == ItineraryTheme.TermaleEBenessere ? "Termale e benessere" : theme.ToString();

    /// <summary>Matches a single public label, allowing casing and surrounding whitespace in older data.</summary>
    public static ItineraryTheme? Parse(string? value) =>
        value is not null && ByLabel.TryGetValue(value.Trim(), out var theme) ? theme : null;
}

/// <summary>Only a single label is accepted. Numeric enum values and combined names are invalid.</summary>
public sealed class ItineraryThemeConverter : JsonConverter<ItineraryTheme>
{
    public override ItineraryTheme Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && ItineraryThemes.Parse(reader.GetString()) is { } theme)
            return theme;
        throw new JsonException("Seleziona un tema tra quelli disponibili.");
    }

    public override void Write(Utf8JsonWriter writer, ItineraryTheme value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Label());
}
