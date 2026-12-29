using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FYI.Controllers;

/// <summary>Normalizes optional visitor comments and required moderation reasons for storage.</summary>
internal static class RatingInputValidation
{
    private const int CommentLimit = 500;

    internal static string? ReadComment(ModelStateDictionary state, string? text)
    {
        if (text is null) return null;
        // Check the original input before trimming. PostgreSQL counts Unicode code points.
        if (text.Contains('\0') || text.EnumerateRunes().Skip(CommentLimit).Any())
            state.AddModelError("comment", $"Inserisci un commento valido di massimo {CommentLimit} caratteri.");
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    // MVC already validates the required reason. PostgreSQL text cannot contain a null character.
    internal static string ReadReason(ModelStateDictionary state, string reason)
    {
        if (reason.Contains('\0')) state.AddModelError("reason", "Indica una motivazione valida.");
        return reason.Trim();
    }
}
