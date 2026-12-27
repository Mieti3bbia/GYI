using GYI.src.dataModels;
using GYI.src.enumerations;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

/// <summary>Parses both draft request formats and keeps nested errors on the original form fields.</summary>
internal static class ItineraryInputValidation
{
    internal const string MinimumStopsMessage = "Aggiungi almeno due tappe fisse distinte.";

    internal static void ValidatePrivateUpdate(ModelStateDictionary state, UpdateDraft input)
    {
        if (input.ExpectedStatus is not (ItineraryStatus.Pending or ItineraryStatus.Withdrawn))
            state.AddModelError("expectedStatus", "Puoi modificare solo una bozza o un itinerario ritirato.");
        if (input.ExpectedStatus == ItineraryStatus.Withdrawn && input.Participation?.AcceptsEconomicStops == true)
            state.AddModelError("participation.acceptsEconomicStops",
                "Puoi riaprire la partecipazione solo dopo aver ripubblicato l’itinerario.");
    }

    internal static ItineraryFields? ReadFields(ModelStateDictionary state, string? title, ItineraryTheme? theme,
        string? description, string? geographicArea)
    {
        StopInputValidation.ValidateText(state, "title", title);
        if (theme is null || !Enum.IsDefined(theme.Value))
            state.AddModelError("theme", "Seleziona un tema tra quelli disponibili.");
        StopInputValidation.ValidateText(state, "description", description);
        StopInputValidation.ValidateText(state, "geographicArea", geographicArea);
        return state.IsValid ? new(title!, theme!.Value, description!, geographicArea!) : null;
    }

    /// <summary>
    /// The original API submits catalog IDs. The editor can also submit ordered selections with
    /// inline details. Both shapes use the same minimum count and the same store representation.
    /// </summary>
    internal static DraftStopChange[] ReadSelection(ModelStateDictionary state,
        DraftStopChange?[]? stops, Guid[]? stopIds = null)
    {
        if (stops is not null && stopIds is not null)
            state.AddModelError("stops", "Invia una sola selezione di tappe.");

        if ((stops?.Length ?? stopIds?.Length ?? 0) < 2)
            state.AddModelError("stopIds", MinimumStopsMessage);

        if (stops is null)
            return stopIds?.Select(id => new DraftStopChange(id, null)).ToArray() ?? [];

        // Validate every row so the editor can correct all errors in one pass.
        var selection = new DraftStopChange[stops.Length];
        for (var index = 0; index < stops.Length; index++)
        {
            var stop = stops[index];
            var field = $"stops[{index}]";
            if (stop is null || (stop.StopId is null && stop.Details is null))
            {
                state.AddModelError(field, "Seleziona una tappa o inserisci i suoi dati.");
                continue;
            }
            if (stop.Details is { } details)
                StopInputValidation.Validate(state, details, field + ".");
            selection[index] = stop;
        }
        return state.IsValid ? selection : [];
    }
}
