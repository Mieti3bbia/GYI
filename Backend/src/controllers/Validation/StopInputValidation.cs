using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

/// <summary>Validation shared by the catalog, inline draft stops and economic proposals.</summary>
internal static class StopInputValidation
{
    /// <summary>Validates a catalog stop or a nested stop, preserving its form field prefix.</summary>
    internal static void Validate(ModelStateDictionary state, DraftStopDetails details, string prefix = "")
    {
        ValidateText(state, prefix + "name", details.Name);
        ValidateText(state, prefix + "description", details.Description);
        ValidateText(state, prefix + "municipality", details.Municipality);
        ValidateText(state, prefix + "province", details.Province);
        ValidateCoordinates(state, details.Latitude, details.Longitude, prefix);
        ValidateCap(state, details.Cap, prefix);

        if (!IsValidPrice(details.Price))
            state.AddModelError(prefix + "price", "Inserisci un prezzo non negativo con al massimo due decimali.");

        ValidateUrl(state, prefix + "sourceUrl", details.SourceUrl);
        ValidateUrl(state, prefix + "coverImageUrl", details.CoverImageUrl);
    }

    // CAPs travel over HTTP as text so that leading zeros survive a round trip.
    internal static void ValidateCap(ModelStateDictionary state, string? cap, string prefix = "")
    {
        if (cap is not { Length: 5 } || cap == "00000" || !cap.All(char.IsAsciiDigit))
            state.AddModelError(prefix + "cap", "Inserisci un CAP valido di cinque cifre.");
    }

    internal static bool IsValidPrice(decimal? value) =>
        value is { } price && price >= 0 && decimal.Round(price, 2) == price;

    private static void ValidateUrl(ModelStateDictionary state, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var url = value.Trim();
        if (url.Any(char.IsControl) || !Uri.TryCreate(url, UriKind.Absolute, out var source) ||
            (source.Scheme != Uri.UriSchemeHttp && source.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(source.Host) || source.UserInfo.Length != 0)
            state.AddModelError(field, "Inserisci un URL completo che inizi con http:// o https://.");
    }

    /// <summary>Requires nonblank text and rejects the null character, which PostgreSQL text cannot store.</summary>
    internal static void ValidateText(ModelStateDictionary state, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            state.AddModelError(field, "Campo obbligatorio.");
        else if (value.Contains('\0'))
            state.AddModelError(field, "Il campo contiene un carattere non valido.");
    }

    internal static void ValidateCoordinates(ModelStateDictionary state, decimal? latitude, decimal? longitude,
        string prefix = "")
    {
        if (latitude is null or < -90 or > 90)
            state.AddModelError(prefix + "latitude", "La latitudine deve essere tra -90 e 90.");
        if (longitude is null or < -180 or > 180)
            state.AddModelError(prefix + "longitude", "La longitudine deve essere tra -180 e 180.");
    }
}
