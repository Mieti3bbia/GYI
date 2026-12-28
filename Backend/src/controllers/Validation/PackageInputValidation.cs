using System.Text.Json;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

internal static class PackageInputValidation
{
    internal static PackageInput? Read(ModelStateDictionary state, PackageRequest request)
    {
        StopInputValidation.ValidateText(state, "name", request.Name);
        var ids = request.ExperienceIds ?? [];
        if (ids.Contains(Guid.Empty) || !PackageInput.HasDistinctMembers(ids))
            state.AddModelError("experienceIds", "Seleziona almeno due esperienze distinte.");
        if (!state.IsValid) return null;

        decimal? price = request.Price.ValueKind == JsonValueKind.Number && request.Price.TryGetDecimal(out var amount)
            ? amount : null;
        return new(request.Name!.Trim(), price, ids, request.Revision);
    }
}
