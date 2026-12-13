using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

/// <summary>Collects shared request validation errors for fixed stops and their reusable fields.</summary>
internal static class StopInputValidation
{
    /// <summary>Validates required metadata, coordinates, CAP, price, and optional source URL.</summary>
    /// <param name="state">The MVC validation state receiving each field error.</param>
    /// <param name="details">The submitted fixed stop data.</param>
    /// <param name="prefix">An optional path such as <c>stops[0].</c> for an inline stop.</param>
    internal static void Validate(ModelStateDictionary state, DraftStopDetails details, string prefix = "")
    {
        ValidateText(state, prefix + "name", details.Name);
        ValidateText(state, prefix + "description", details.Description);
        ValidateText(state, prefix + "municipality", details.Municipality);
        ValidateText(state, prefix + "province", details.Province);
        ValidateCoordinate(state, prefix + "latitude", details.Latitude, 90, "latitudine");
        ValidateCoordinate(state, prefix + "longitude", details.Longitude, 180, "longitudine");

        if (!IsValidCap(details.Cap))
            state.AddModelError(prefix + "cap", "Inserisci un CAP valido di cinque cifre.");

        if (details.Price is not { } price || price < 0 || decimal.Round(price, 2) != price)
            state.AddModelError(prefix + "price", "Inserisci un prezzo non negativo con al massimo due decimali.");

        ValidateUrl(state, prefix + "sourceUrl", details.SourceUrl);
        ValidateUrl(state, prefix + "coverImageUrl", details.CoverImageUrl);
    }

    private static void ValidateUrl(ModelStateDictionary state, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var url = value.Trim();
        if (url.Any(char.IsControl) || !Uri.TryCreate(url, UriKind.Absolute, out var source) ||
            (source.Scheme != Uri.UriSchemeHttp && source.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(source.Host) || source.UserInfo.Length != 0)
            state.AddModelError(field, "Inserisci un URL completo che inizi con http:// o https://.");
    }

    /// <summary>Recognizes a five-digit ASCII CAP from 00001 through 99999, including leading zeroes.</summary>
    internal static bool IsValidCap(string? cap) =>
        cap is { Length: 5 } && cap != "00000" && cap.All(char.IsAsciiDigit);

    /// <summary>Requires nonblank text and rejects the null character, which PostgreSQL text cannot store.</summary>
    internal static void ValidateText(ModelStateDictionary state, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            state.AddModelError(field, "Campo obbligatorio.");
        else if (value.Contains('\0'))
            state.AddModelError(field, "Il campo contiene un carattere non valido.");
    }

    /// <summary>Checks that a submitted coordinate is present and within its inclusive signed limit.</summary>
    /// <param name="state">The MVC validation state receiving the error.</param>
    /// <param name="field">The request field path.</param>
    /// <param name="value">The submitted coordinate.</param>
    /// <param name="limit">The absolute bound of 90 for latitude or 180 for longitude.</param>
    /// <param name="label">The coordinate name in the validation message.</param>
    internal static void ValidateCoordinate(
        ModelStateDictionary state, string field, decimal? value, int limit, string label)
    {
        if (!value.HasValue || value < -limit || value > limit)
            state.AddModelError(field, $"La {label} deve essere tra {-limit} e {limit}.");
    }
}
