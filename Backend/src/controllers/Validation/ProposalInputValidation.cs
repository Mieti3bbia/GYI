using System.Globalization;
using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using static FYI.Controllers.StopInputValidation;

namespace FYI.Controllers;

/// <summary>Normalizes proposal fields after validating the destination, pricing and weekly schedule.</summary>
internal static class ProposalInputValidation
{
    // Matches the price check on economic_stop_proposal. Catalog stops have no upper limit.
    private const decimal MaximumProposalPrice = 9_999_999.99m;

    internal static void ValidateDestination(ModelStateDictionary state, Guid itinerary, Guid departure, Guid arrival)
    {
        if (itinerary == Guid.Empty)
            state.AddModelError("itineraryId", "Scegli un itinerario.");
        if (departure == Guid.Empty || arrival == Guid.Empty || departure == arrival)
            state.AddModelError("segment", "Scegli un segmento del percorso.");
    }

    internal static void ValidateDeadline(ModelStateDictionary state, CancellationDeadlineInput input, bool required)
    {
        if (required && !input.DeadlineSpecified)
            state.AddModelError("cancellationDeadlineHours", "Indica le ore o usa null per rimuovere il termine.");
        else if (input.CancellationDeadlineHours is < 0)
            state.AddModelError("cancellationDeadlineHours", "Inserisci un numero intero di ore maggiore o uguale a zero.");
    }

    /// <summary>Validates all fields before building the normalized proposal passed to the store.</summary>
    internal static EconomicStopInput? Read(ModelStateDictionary state, ProposeEconomicStop input)
    {
        ValidateText(state, "name", input.Name);
        ValidateText(state, "description", input.Description);
        ValidateCoordinates(state, input.Latitude, input.Longitude);
        var (pricingType, price) = ReadPricing(state, input);
        ValidateDestination(state, input.ItineraryId, input.DepartureStopId, input.ArrivalStopId);
        if (input.DurationMinutes is <= 0)
            state.AddModelError("durationMinutes", "Inserisci una durata positiva in minuti interi.");
        ValidateDeadline(state, input, required: false);

        var availability = ReadAvailability(state, input.Availability);

        if (!state.IsValid) return null;
        return new(input.ItineraryId, input.DepartureStopId, input.ArrivalStopId,
            input.Name!.Trim(), input.Description!.Trim(), input.Latitude!.Value, input.Longitude!.Value,
            price, pricingType, availability, input.DurationMinutes, input.CancellationDeadlineHours)
        {
            ClearCancellationDeadline = input.Revision.HasValue && input.DeadlineSpecified &&
                input.CancellationDeadlineHours is null
        };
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

    /// <summary>The original API omitted the revision on the first review.</summary>
    internal static (int Revision, bool Approve, string? Reason) ReadReview(
        ModelStateDictionary state, ReviewEconomicStop input)
    {
        var approve = input.Approve == true;
        if (!approve) ValidateText(state, "reason", input.Reason);
        return (input.Revision ?? 1, approve, approve ? null : input.Reason?.Trim());
    }
}
