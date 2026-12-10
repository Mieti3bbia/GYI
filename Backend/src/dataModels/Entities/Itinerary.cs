using GYI.src.enumerations;

namespace GYI.DataModels.Entities;

/// <summary>
/// An itinerary stored in <c>fyi.itinerary</c>.
/// </summary>
public sealed class Itinerary
{
    /// <summary>The itinerary's unique identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The itinerary's title, which must be unique.</summary>
    public required string Title { get; set; }

    /// <summary>The itinerary's theme, or <see langword="null"/> when unset.</summary>
    public string? Theme { get; set; }

    /// <summary>A description of the itinerary.</summary>
    public required string Description { get; set; }

    /// <summary>The geographic area the itinerary covers, or <see langword="null"/> when unset.</summary>
    public string? GeographicArea { get; set; }

    /// <summary>The itinerary's publication status.</summary>
    public required ItineraryStatus Status { get; set; }

    /// <summary>Whether tourists may customize the itinerary.</summary>
    public bool IsCustomizable { get; set; }

    /// <summary>Whether the itinerary accepts stops that charge a fee.</summary>
    public bool AcceptsEconomicStops { get; set; }

    /// <summary>The average trip price in euro, or <see langword="null"/> when economic stops are not accepted.</summary>
    public decimal? AverageTripPrice { get; set; }

    /// <summary>The identifier of the user who created the itinerary, or <see langword="null"/> when unset.</summary>
    public Guid? CreatedBy { get; set; }

    /// <summary>The identifier of the user who last updated the itinerary, or <see langword="null"/> when unset.</summary>
    public Guid? UpdatedBy { get; set; }

    /// <summary>When the itinerary was created, or <see langword="null"/> when unset.</summary>
    public DateTime? CreatedAt { get; set; }

    /// <summary>When the itinerary was last updated, or <see langword="null"/> when unset.</summary>
    public DateTime? UpdatedAt { get; set; }
}
