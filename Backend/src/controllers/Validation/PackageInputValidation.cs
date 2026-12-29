using System.Text.Json;
using GYI.src.dataModels;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

/// <summary>Checks the package name and distinct member IDs before the store validates ownership and price.</summary>
internal static class PackageInputValidation
{
    internal static PackageInput? Read(ModelStateDictionary state, PackageRequest request)
    {
        StopInputValidation.ValidateText(state, "name", request.Name);
        var ids = request.ExperienceIds ?? [];
        if (ids.Contains(Guid.Empty) || !PackageInput.HasDistinctMembers(ids))
            state.AddModelError("experienceIds", "Seleziona almeno due esperienze distinte.");
        if (!state.IsValid) return null;

        return new(request.Name!.Trim(), ReadPrice(request.Price), ids, request.Revision);
    }

    // The discount limit depends on the approved members locked by the store.
    private static decimal? ReadPrice(JsonElement price) =>
        price.ValueKind == JsonValueKind.Number && price.TryGetDecimal(out var value) ? value : null;
}
