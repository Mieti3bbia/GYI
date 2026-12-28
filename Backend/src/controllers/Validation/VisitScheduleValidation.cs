using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

/// <summary>Bind the dates to selected experiences, reporting errors at their original request indices.</summary>
internal static class VisitScheduleValidation
{
    internal static IReadOnlyDictionary<Guid, DateTimeOffset?>? Read(ModelStateDictionary state,
        IEnumerable<EconomicStopVariant> selected, PlannedVisitInput?[]? input, DateTimeOffset now)
    {
        var dates = new Dictionary<Guid, DateTimeOffset?>();
        if (input is not { Length: > 0 }) return dates;

        var experiences = selected.ToDictionary(item => item.Id);
        foreach (var (index, entry) in input.Index())
        {
            var key = $"plannedVisits[{index}]";
            // Even clearing a date counts as an entry for duplicate detection.
            if (entry is null || !experiences.TryGetValue(entry.ExperienceId, out var item))
                state.AddModelError(key + ".experienceId", "Scegli un’esperienza inclusa nel percorso.");
            else if (!dates.TryAdd(item.Id, null))
                state.AddModelError(key + ".experienceId", "Indica una sola data per esperienza.");
            else if (entry.PlannedAt is { } value)
                dates[item.Id] = ReadStart(state, key + ".plannedAt", item, value, now);
        }
        return state.IsValid ? dates : null;
    }

    private static DateTimeOffset? ReadStart(ModelStateDictionary state, string field, EconomicStopVariant item,
        string value, DateTimeOffset now)
    {
        if (!VisitTime.TryParse(value, out var start))
            state.AddModelError(field, "Indica una data e un’ora valide per la visita.");
        else if (start < now)
            state.AddModelError(field, "La data e l’ora della visita non possono essere nel passato.");
        else if (!PlannedVisit.IsAvailable(item, start))
            state.AddModelError(field, "Scegli un giorno e un orario nelle fasce di disponibilità dell’esperienza.");
        else return start;
        return null;
    }
}
