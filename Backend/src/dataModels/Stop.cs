using System.Text.Json.Nodes;
using GYI.src.dataModels.interfaces;
using System.Globalization;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>
/// A catalog stop with the coordinates and eligibility exposed to clients.
/// </summary>
public class Stop : IDataModel
{
    private decimal numericCap;

    internal decimal NumericCap { init => numericCap = value; }

    /// <summary>The stop's unique identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The stop's name.</summary>
    public required string Name { get; set; }

    /// <summary>The stop's description.</summary>
    public required string Description { get; set; }

    /// <summary>The stop's latitude.</summary>
    public decimal Latitude { get; set; }

    /// <summary>The stop's longitude.</summary>
    public decimal Longitude { get; set; }

    /// <summary>Whether the stop is fixed.</summary>
    public bool IsFixed { get; set; }

    /// <summary>The stop's publication status.</summary>
    public required string Status { get; set; }

    /// <summary>The stop's postal code as five digits, or <see langword="null"/> when it is not a valid CAP.</summary>
    public string? Cap
    {
        get => numericCap is > 0 and <= 99999 && decimal.Truncate(numericCap) == numericCap
            ? numericCap.ToString("00000", CultureInfo.InvariantCulture)
            : null;
        set => numericCap = decimal.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var cap)
            ? cap
            : 0;
    }

    /// <summary>The stop's price.</summary>
    public decimal Price { get; set; }

    /// <summary>The stop's municipality, or <see langword="null"/> when unknown.</summary>
    public string? Municipality { get; set; }

    /// <summary>The stop's province, or <see langword="null"/> when unknown.</summary>
    public string? Province { get; set; }

    /// <summary>The stop's source URL, or <see langword="null"/> for manually entered stops.</summary>
    public string? SourceUrl { get; set; }

    /// <summary>Optional cover image supplied by the editor.</summary>
    public string? CoverImageUrl { get; set; }

    /// <summary>The identifier of the user who proposed the stop, or <see langword="null"/> when unset.</summary>
    public Guid? ProposedBy { get; set; }

    /// <summary>When the stop was created, or <see langword="null"/> when unset.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>When the stop was last updated, or <see langword="null"/> when unset.</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>The identifier of the user who approved the stop, or <see langword="null"/> when unset.</summary>
    public Guid? ApprovedBy { get; set; }

    /// <summary>When the stop was approved, or <see langword="null"/> when unset.</summary>
    public DateTime? ApprovedAt { get; set; }

    /// <summary>Whether the stop is a valid fixed stop that an editor can add to an itinerary.</summary>
    public bool CanAddToItinerary =>
        IsFixed && Status == nameof(PublicationStatusEnum.Accepted)
        && Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180
        && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Description);

    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);
}
