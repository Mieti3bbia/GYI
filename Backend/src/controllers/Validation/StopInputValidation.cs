using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using System.Globalization;

namespace FYI.Controllers;

/// <summary>Validation shared by the catalog, inline draft stops and economic proposals.</summary>
internal static class StopInputValidation
{
    // Matches the price check on economic_stop_proposal. Catalog stops have no upper limit.
    private const decimal MaximumProposalPrice = 9_999_999.99m;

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

    /// <summary>Validates all fields before building the normalized proposal passed to the store.</summary>
    internal static EconomicStopInput? ReadProposal(ModelStateDictionary state, ProposeEconomicStop input)
    {
        ValidateText(state, "name", input.Name);
        ValidateText(state, "description", input.Description);
        ValidateCoordinates(state, input.Latitude, input.Longitude);
        var (pricingType, price) = ReadPricing(state, input);
        if (input.ItineraryId == Guid.Empty)
            state.AddModelError("itineraryId", "Scegli un itinerario.");
        if (input.DepartureStopId == Guid.Empty || input.ArrivalStopId == Guid.Empty || input.DepartureStopId == input.ArrivalStopId)
            state.AddModelError("segment", "Scegli un segmento del percorso.");
        if (input.DurationMinutes is <= 0)
            state.AddModelError("durationMinutes", "Inserisci una durata positiva in minuti interi.");

        var availability = ReadAvailability(state, input.Availability);

        return state.IsValid ? new(input.ItineraryId, input.DepartureStopId, input.ArrivalStopId,
            input.Name!.Trim(), input.Description!.Trim(), input.Latitude!.Value, input.Longitude!.Value,
            price, pricingType, availability, input.DurationMinutes) : null;
    }

    private static (PricingType Type, decimal Price) ReadPricing(ModelStateDictionary state, ProposeEconomicStop input)
    {
        // Earlier clients send only a price. Never reinterpret an explicit Paid request as free.
        var type = input.PricingType ?? (input.Price == 0 ? nameof(PricingType.Free) : nameof(PricingType.Paid));
        if (type == nameof(PricingType.Free))
        {
            if (input.Price is not (null or 0))
                state.AddModelError("price", "Per un’esperienza gratuita il prezzo deve essere zero.");
            return (PricingType.Free, 0m);
        }
        if (type != nameof(PricingType.Paid))
        {
            state.AddModelError("pricingType", "Scegli una tariffa valida tra Gratuita e A pagamento.");
            return default;
        }
        if (!IsValidPrice(input.Price) || input.Price is 0 or > MaximumProposalPrice)
            state.AddModelError("price", "Inserisci un prezzo da 0,01 a 9.999.999,99 € a persona con al massimo due decimali.");
        return (PricingType.Paid, input.Price.GetValueOrDefault());
    }

    private static EconomicStopTimeRange[]? ReadAvailability(ModelStateDictionary state, EconomicStopTimeRange?[]? input)
    {
        if (input is null) return null;
        var ranges = new List<EconomicStopTimeRange>(input.Length);
        foreach (var range in input)
        {
            if (range is null || range.Day is < 1 or > 7 ||
                !TimeOnly.TryParseExact(range.Start, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !TimeOnly.TryParseExact(range.End, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) ||
                start >= end)
            {
                state.AddModelError("availability", "Inserisci giorni e fasce valide nello stesso giorno, con inizio precedente alla fine.");
                return null;
            }
            ranges.Add(range);
        }

        var ordered = ranges.OrderBy(range => range.Day).ThenBy(range => range.Start, StringComparer.Ordinal).ToArray();
        for (var index = 1; index < ordered.Length; index++)
        {
            if (ordered[index - 1].Day == ordered[index].Day &&
                string.CompareOrdinal(ordered[index - 1].End, ordered[index].Start) > 0)
            {
                state.AddModelError("availability", "Le fasce dello stesso giorno non possono sovrapporsi.");
                return null;
            }
        }
        return ordered;
    }

    // CAPs travel over HTTP as text so that leading zeros survive a round trip.
    internal static void ValidateCap(ModelStateDictionary state, string? cap, string prefix = "")
    {
        if (cap is not { Length: 5 } || cap == "00000" || !cap.All(char.IsAsciiDigit))
            state.AddModelError(prefix + "cap", "Inserisci un CAP valido di cinque cifre.");
    }

    private static bool IsValidPrice(decimal? value) =>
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

    private static void ValidateCoordinates(ModelStateDictionary state, decimal? latitude, decimal? longitude,
        string prefix = "")
    {
        if (latitude is null or < -90 or > 90)
            state.AddModelError(prefix + "latitude", "La latitudine deve essere tra -90 e 90.");
        if (longitude is null or < -180 or > 180)
            state.AddModelError(prefix + "longitude", "La longitudine deve essere tra -180 e 180.");
    }
}
