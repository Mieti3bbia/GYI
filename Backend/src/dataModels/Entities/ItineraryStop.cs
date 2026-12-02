namespace FYI.DataModels.Entities;

/// <summary>
/// The link between an itinerary and a stop stored in <c>fyi.itinerary_stops</c>.
/// </summary>
public sealed class ItineraryStop
{
    /// <summary>The link's unique identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The identifier of the linked itinerary.</summary>
    public Guid ItineraryId { get; set; }

    /// <summary>The identifier of the linked stop.</summary>
    public Guid StopId { get; set; }

    /// <summary>The position of the stop within the itinerary.</summary>
    public decimal Order { get; set; }

    /// <summary>The identifier of the user who created the link, or <see langword="null"/> when unset.</summary>
    public Guid? CreatedBy { get; set; }

    /// <summary>The identifier of the user who last updated the link, or <see langword="null"/> when unset.</summary>
    public Guid? UpdatedBy { get; set; }

    /// <summary>When the link was created, or <see langword="null"/> when unset.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>When the link was last updated, or <see langword="null"/> when unset.</summary>
    public DateTime? UpdatedAt { get; set; }
}
