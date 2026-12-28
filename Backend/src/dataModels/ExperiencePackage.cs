using System.Text.Json.Serialization;

namespace GYI.src.dataModels;

/// <summary>Prices of the individual experiences are for comparison only.</summary>
public sealed record PackageItem(Guid Id, string Name, decimal Price);

/// <summary>One offer for a directed segment. Moderation details are private.</summary>
public sealed record ExperiencePackage(
    Guid Id, string Name, decimal Price, string Status, int Revision,
    Guid ItineraryId, string ItineraryTitle, Guid DepartureStopId, Guid ArrivalStopId,
    string DepartureName, string ArrivalName, IReadOnlyList<PackageItem> Experiences,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OperatorName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RejectionReason)
{
    // Visible only to the operator and editor, when reviewing a different submission.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExperiencePackage? ActiveVersion { get; init; }

    public decimal IndividualTotal => Experiences.Sum(item => item.Price);
    public IEnumerable<Guid> ExperienceIds => Experiences.Select(item => item.Id);
}

/// <summary>Submission and decision are separate. Archiving an approval does not erase its outcome.</summary>
public sealed record PackageHistoryEntry(ExperiencePackage Package, Guid AuthorId, string AuthorName,
    DateTime CreatedAt, string Outcome, Guid? ReviewedBy, DateTime? ReviewedAt, DateTime? ArchivedAt, DateTime? DeletedAt);

/// <summary>The route, segment and operator are always resolved by the server.</summary>
public sealed record PackageInput(string Name, decimal? Price, Guid[] ExperienceIds, int? Revision);
