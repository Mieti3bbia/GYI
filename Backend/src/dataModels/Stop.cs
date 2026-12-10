using System.Text.Json.Nodes;
using GYI.src.dataModels.interfaces;
using System.Globalization;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>
/// A read-only view of a stop exposed to clients.
/// </summary>
/// <remarks>
/// Wraps a <see cref="GYI.DataModels.Entities.Stop"/> and derives client-facing values such as the
/// formatted postal code and <see cref="CanAddToItinerary"/>.
/// </remarks>
public sealed class Stop(GYI.DataModels.Entities.Stop data) : IDataModel
{
    /// <summary>The stop's unique identifier.</summary>
    public Guid Id => data.Id;

    /// <summary>The stop's name.</summary>
    public string Name => data.Name;

    /// <summary>The stop's description.</summary>
    public string Description => data.Description;

    /// <summary>The stop's moderation status.</summary>
    public string Status => data.Status;

    /// <summary>The stop's latitude.</summary>
    public decimal Latitude => data.CoordinateY;

    /// <summary>The stop's longitude.</summary>
    public decimal Longitude => data.CoordinateX;

    /// <summary>The stop's postal code as five digits, or <see langword="null"/> when it is not a valid CAP.</summary>
    public string? Cap => data.Cap is > 0 and <= 99999 && decimal.Truncate(data.Cap) == data.Cap
        ? data.Cap.ToString("00000", CultureInfo.InvariantCulture)
        : null;

    /// <summary>The stop's price.</summary>
    public decimal Price => data.Price;

    /// <summary>The stop's municipality, or <see langword="null"/> when unknown.</summary>
    public string? Municipality => data.Municipality;

    /// <summary>The stop's province, or <see langword="null"/> when unknown.</summary>
    public string? Province => data.Province;

    /// <summary>The stop's source URL, or <see langword="null"/> for manually entered stops.</summary>
    public string? SourceUrl => data.SourceUrl;

    /// <summary>When the proposal was created.</summary>
    public DateTime? CreatedAt => data.CreatedAt;

    /// <summary>When the proposal was last updated.</summary>
    public DateTime? UpdatedAt => data.UpdatedAt;

    /// <summary>Whether the stop is a valid fixed stop that an editor can add to an itinerary.</summary>
    public bool CanAddToItinerary => data.IsFixed && data.Status == nameof(PublicationStatusEnum.Accepted)
        && Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180
        && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Description);

    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);
}

/// <summary>
/// A recorded change to an operator's proposal.
/// </summary>
public sealed record ProposalHistoryEntry(
    Guid Id, string Action, string? PreviousStatus, string NewStatus, DateTime CreatedAt);
