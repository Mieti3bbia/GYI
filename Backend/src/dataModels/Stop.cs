using System.Text.Json.Nodes;
using GYI.src.dataModels.interfaces;
using System.Globalization;
using GYI.src.enumerations;

namespace GYI.src.dataModels;

/// <summary>
/// A view of a stop exposed to clients.
/// </summary>
/// <remarks>
/// Wraps a <see cref="FYI.DataModels.Entities.Stop"/> and derives client-facing values such as the
/// formatted postal code and <see cref="CanAddToItinerary"/>.
/// </remarks>
public class Stop(FYI.DataModels.Entities.Stop data) : IDataModel
{
    /// <summary>The stop's unique identifier.</summary>
    public Guid Id { get => data.Id; set => data.Id = value; }

    /// <summary>The stop's name.</summary>
    public string Name { get => data.Name; set => data.Name = value; }

    /// <summary>The stop's description.</summary>
    public string Description { get => data.Description; set => data.Description = value; }

    /// <summary>The stop's latitude.</summary>
    public decimal Latitude { get => data.CoordinateY; set => data.CoordinateY = value; }

    /// <summary>The stop's longitude.</summary>
    public decimal Longitude { get => data.CoordinateX; set => data.CoordinateX = value; }

    /// <summary>Whether the stop is fixed.</summary>
    public bool IsFixed { get => data.IsFixed; set => data.IsFixed = value; }

    /// <summary>The stop's publication status.</summary>
    public string Status { get => data.Status; set => data.Status = value; }

    /// <summary>The stop's postal code as five digits, or <see langword="null"/> when it is not a valid CAP.</summary>
    public string? Cap
    {
        get => data.Cap is > 0 and <= 99999 && decimal.Truncate(data.Cap) == data.Cap
            ? data.Cap.ToString("00000", CultureInfo.InvariantCulture)
            : null;
        set => data.Cap = decimal.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var cap)
            ? cap
            : 0;
    }

    /// <summary>The stop's price.</summary>
    public decimal Price { get => data.Price; set => data.Price = value; }

    /// <summary>The stop's municipality, or <see langword="null"/> when unknown.</summary>
    public string? Municipality { get => data.Municipality; set => data.Municipality = value; }

    /// <summary>The stop's province, or <see langword="null"/> when unknown.</summary>
    public string? Province { get => data.Province; set => data.Province = value; }

    /// <summary>The stop's source URL, or <see langword="null"/> for manually entered stops.</summary>
    public string? SourceUrl { get => data.SourceUrl; set => data.SourceUrl = value; }

    /// <summary>The identifier of the user who proposed the stop, or <see langword="null"/> when unset.</summary>
    public Guid? ProposedBy { get => data.ProposedBy; set => data.ProposedBy = value; }

    /// <summary>When the stop was created, or <see langword="null"/> when unset.</summary>
    public DateTime? CreatedAt { get => data.CreatedAt; set => data.CreatedAt = value; }

    /// <summary>When the stop was last updated, or <see langword="null"/> when unset.</summary>
    public DateTime? UpdatedAt { get => data.UpdatedAt; set => data.UpdatedAt = value; }

    /// <summary>The identifier of the user who approved the stop, or <see langword="null"/> when unset.</summary>
    public Guid? ApprovedBy { get => data.ApprovedBy; set => data.ApprovedBy = value; }

    /// <summary>When the stop was approved, or <see langword="null"/> when unset.</summary>
    public DateTime? ApprovedAt { get => data.ApprovedAt; set => data.ApprovedAt = value; }

    /// <summary>Whether the stop is a valid fixed stop that an editor can add to an itinerary.</summary>
    public bool CanAddToItinerary
    {
        get => data.IsFixed && data.Status == nameof(PublicationStatusEnum.Accepted)
            && Latitude is >= -90 and <= 90 && Longitude is >= -180 and <= 180
            && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Description);
    }

    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);


    // override object.Equals
        public override bool Equals(object? obj)
        {            
            if (obj == null || GetType() != obj.GetType())
            {
                return false;
            }

            Stop other = (Stop)obj;
            return (Id == other.Id || Name == other.Name);
        }
        
        // override object.GetHashCode
        public override int GetHashCode()
        {
            return HashCode.Combine(Id, Name);
        }
}
