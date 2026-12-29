using System.Text.Json.Serialization;

namespace GYI.src.dataModels;

/// <summary>Prices of the individual experiences are for comparison only.</summary>
public sealed record PackageItem(Guid Id, string Name, decimal Price, int? CancellationDeadlineHours = null,
    decimal? AverageScore = null, int RatingCount = 0, int? Position = null);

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

    // A pending or rejected submission may be newer than the approved version visible to visitors.
    internal static ExperiencePackage Latest(IEnumerable<ExperiencePackage> versions)
    {
        var latest = versions.MaxBy(item => item.Revision)!;
        var active = versions.SingleOrDefault(item => item.Status == "approved" && item.Revision != latest.Revision);
        return active is null ? latest : latest with { ActiveVersion = active };
    }

    // Archiving or disabling an offer changes its status, while the review outcome stays the same.
    internal string ReviewOutcome(DateTime? reviewedAt) => reviewedAt switch
    {
        null => Status,
        _ when RejectionReason is null => "approved",
        _ => "rejected"
    };

    public decimal IndividualTotal => Experiences.Sum(item => item.Price);
    public IEnumerable<Guid> ExperienceIds => Experiences.Select(item => item.Id);

    /// <summary>Use the same live ranking for standalone and bundled experiences, preserving package order.</summary>
    internal static IReadOnlyList<ExperiencePackage> ForVisitor(IReadOnlyList<ExperiencePackage> packages,
        IReadOnlyList<EconomicStopVariant> variants)
    {
        if (packages.Count == 0) return packages;
        var available = variants.ToDictionary(item => item.Id);
        PackageItem WithRatings(PackageItem item)
        {
            var current = available[item.Id];
            return item with
            {
                Position = current.Position,
                AverageScore = current.AverageScore,
                RatingCount = current.RatingCount
            };
        }

        // A withdrawal can commit between the catalog and variant reads on the public detail endpoint.
        return packages.Where(offer => offer.ExperienceIds.All(available.ContainsKey))
            .Select(offer => offer with { Experiences = offer.Experiences.Select(WithRatings).ToArray() })
            .ToArray();
    }
}

/// <summary>Submission and decision are separate. Archiving an approval does not erase its outcome.</summary>
public sealed record PackageHistoryEntry(ExperiencePackage Package, Guid AuthorId, string AuthorName,
    DateTime CreatedAt, string Outcome, Guid? ReviewedBy, DateTime? ReviewedAt, DateTime? ArchivedAt, DateTime? DeletedAt);

/// <summary>The route, segment and operator are always resolved by the server.</summary>
public sealed record PackageInput(string Name, decimal? Price, Guid[] ExperienceIds, int? Revision)
{
    internal static bool HasDistinctMembers(Guid[] ids) => ids.Length >= 2 && ids.Distinct().Count() == ids.Length;

    internal decimal? DiscountedPrice(decimal individualTotal) =>
        Price is decimal value && value > 0 && value < individualTotal && decimal.Round(value, 2) == value
            ? value : null;
}
