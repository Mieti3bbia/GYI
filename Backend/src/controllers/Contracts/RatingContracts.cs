using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace FYI.Controllers;

public sealed record RateExperience(
    [Required(ErrorMessage = "Indica un voto.")]
    [Range(1, 5, ErrorMessage = "Il voto deve essere un numero intero da 1 a 5.")]
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] int? Score,
    string? Comment);

public sealed record HideComment([Required(ErrorMessage = "Indica il motivo della moderazione.")] string? Reason);
