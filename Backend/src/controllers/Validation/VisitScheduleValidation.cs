using System.Globalization;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

/// <summary>Validate the current request against the same approved offers used to compute its total.</summary>
internal static class VisitScheduleValidation
{
    private static readonly string[] LocalFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"];
    private static readonly string[] InstantFormats = LocalFormats
        .SelectMany(format => new[] { format + "zzz", format + "'Z'" }).ToArray();

    internal static VisitSelection? Preview(ModelStateDictionary state, VisitSelection selection,
        PlannedVisitInput?[]? input, DateTimeOffset now)
    {
        var experiences = selection.Experiences.Concat(selection.BundledExperiences).ToDictionary(item => item.Id);
        var dates = new Dictionary<Guid, DateTimeOffset?>();
        foreach (var (index, entry) in (input ?? []).Index())
        {
            var key = $"plannedVisits[{index}]";
            if (entry is null || !experiences.TryGetValue(entry.ExperienceId, out var item))
            {
                state.AddModelError(key + ".experienceId", "Scegli un’esperienza inclusa nel percorso.");
                continue;
            }
            if (!dates.TryAdd(entry.ExperienceId, null))
            {
                state.AddModelError(key + ".experienceId", "Indica una sola data per esperienza.");
                continue;
            }
            if (entry.PlannedAt is null) continue;
            var field = key + ".plannedAt";
            if (!TryReadStart(entry.PlannedAt, out var start))
                state.AddModelError(field, "Indica una data e un’ora valide per la visita.");
            else if (start < now)
                state.AddModelError(field, "La data e l’ora della visita non possono essere nel passato.");
            else if (!PlannedVisit.IsAvailable(item, start))
                state.AddModelError(field, "Scegli un giorno e un orario nelle fasce di disponibilità dell’esperienza.");
            else
                dates[item.Id] = start;
        }

        if (!state.IsValid) return null;
        return selection with
        {
            EvaluatedAt = now,
            PlannedVisits = experiences.Values.Select(item =>
                PlannedVisit.Calculate(item, dates.GetValueOrDefault(item.Id), now)).ToArray()
        };
    }

    private static bool TryReadStart(string value, out DateTimeOffset start)
    {
        // datetime-local carries no offset. Never infer the venue's time zone from the API host.
        if (DateTime.TryParseExact(value, LocalFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
                out var local) && !PlannedVisit.VenueZone.IsInvalidTime(local))
        {
            start = TimeZoneInfo.ConvertTimeToUtc(local, PlannedVisit.VenueZone);
            return true;
        }
        return DateTimeOffset.TryParseExact(value, InstantFormats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out start);
    }
}
