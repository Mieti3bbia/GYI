namespace FYI.DataModels.Entities;

/// <summary>
/// A stop (point of interest) stored in <c>fyi.stop</c>.
/// </summary>
/// <remarks>
/// <see cref="CoordinateX"/> is longitude and <see cref="CoordinateY"/> is latitude, so the
/// column names do not match the axis names.
/// </remarks>
public sealed class Stop
{
    /// <summary>The stop's unique identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>The stop's name.</summary>
    public required string Name { get; set; }

    /// <summary>A description of the stop.</summary>
    public required string Description { get; set; }

    /// <summary>The stop's publication status, such as <c>accepted</c> or <c>proposed</c>.</summary>
    public required string Status { get; set; }

    /// <summary>Whether the stop is a fixed catalog stop selected by an editor.</summary>
    public bool IsFixed { get; set; }

    /// <summary>The municipality the stop belongs to, or <see langword="null"/> when unknown.</summary>
    public string? Municipality { get; set; }

    /// <summary>The province the stop belongs to, or <see langword="null"/> when unknown.</summary>
    public string? Province { get; set; }

    /// <summary>The URL the stop's data came from, or <see langword="null"/> for manually entered stops.</summary>
    public string? SourceUrl { get; set; }

    /// <summary>The postal code (CAP) of the stop.</summary>
    public decimal Cap { get; set; }

    /// <summary>The stop's price, which must not be negative.</summary>
    public decimal Price { get; set; }

    /// <summary>The stop's longitude.</summary>
    public decimal CoordinateX { get; set; }

    /// <summary>The stop's latitude.</summary>
    public decimal CoordinateY { get; set; }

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
}
