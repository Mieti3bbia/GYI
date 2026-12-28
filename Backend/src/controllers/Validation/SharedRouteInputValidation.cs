using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

/// <summary>Validate the ordered ID lists without conflating an empty visit with an omitted selection.</summary>
internal static class SharedRouteInputValidation
{
    internal static bool IsValid(ModelStateDictionary state, CreateSharedRoute input)
    {
        static bool Invalid(Guid[] ids) => ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Length;
        if ((input.ExperienceIds is null && input.PackageIds is null) || Invalid(input.ExperienceIds ?? []))
            state.AddModelError("experienceIds", "Seleziona esperienze valide e distinte.");
        if (Invalid(input.PackageIds ?? []))
            state.AddModelError("packageIds", "Seleziona pacchetti validi e distinti.");
        if (input.PackageRevisions is { } versions &&
            (versions.Length != (input.PackageIds?.Length ?? 0) || versions.Any(revision => revision < 1)))
            state.AddModelError("packageRevisions", "Indica una versione valida per ciascun pacchetto selezionato.");
        return state.IsValid;
    }
}
