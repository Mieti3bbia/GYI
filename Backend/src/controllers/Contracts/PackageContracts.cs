using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace FYI.Controllers;

// Keep malformed prices until the store can report the actual limit for the selected experiences.
public sealed record PackageRequest(string? Name, Guid[]? ExperienceIds, JsonElement Price,
    [Range(1, int.MaxValue)] int? Revision = null);
