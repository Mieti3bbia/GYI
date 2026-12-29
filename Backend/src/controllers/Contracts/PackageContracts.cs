using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace FYI.Controllers;

/// <summary>Retains the raw price so the store can report the current limit even for malformed amounts.</summary>
public sealed record PackageRequest(string? Name, Guid[]? ExperienceIds, JsonElement Price,
    [Range(1, int.MaxValue)] int? Revision = null);
