using GYI.src.dataModels;
using GYI.src.enumerations;

namespace tests;

/// <summary>Builds independent, deterministic models for eligibility, ordering, and serialization tests.</summary>
internal static class TestSampleFactory
{
    /// <summary>Creates an accepted catalog stop with complete metadata and a CAP that needs zero padding.</summary>
    internal static Stop CreateSampleStop() => new()
    {
        Id = new Guid("00000000-0000-0000-0000-000000000001"),
        Name = "Father Pio statue",
        Description = "A very inspiring and relaxing spot. Very ideal for being alive.",
        Latitude = 12.861341m,
        Longitude = 48.067690m,
        IsFixed = true,
        Status = nameof(PublicationStatusEnum.Accepted),
        Cap = "144",
        Price = 99.99m,
        Municipality = "Lignano",
        Province = "Udine",
        SourceUrl = "https://example.com/father-pio-statue",
        ProposedBy = new Guid("17287e3c-4f5b-4a1d-9c2e-8f6b7e8c9d1a"),
        CreatedAt = new DateTime(2024, 1, 1, 12, 0, 0),
        UpdatedAt = new DateTime(2024, 1, 2, 12, 0, 0),
        ApprovedBy = new Guid("3f2e1d4c-5b6a-4e7f-8c9d-0a1b2c3d4e5f"),
        ApprovedAt = new DateTime(2024, 1, 3, 12, 0, 0)
    };

    /// <summary>Creates a new route containing fixed and optional stops in several publication states.</summary>
    internal static Itinerary CreateSampleItinerary() => new()
    {
        Id = new Guid("00000000-0000-0000-0000-000000000001"),
        Title = "Lignano 'n' Pio",
        Theme = ItineraryTheme.Artistico,
        Description = "A trip through Lignano.",
        GeographicArea = "Liguria",
        Status = ItineraryStatus.Confirmed,
        IsCustomizable = true,
        AcceptsEconomicStops = true,
        CreatedBy = new Guid("17287e3c-4f5b-4a1d-9c2e-8f6b7e8c9d1a"),
        UpdatedBy = new Guid("3f2e1d4c-5b6a-4e7f-8c9d-0a1b2c3d4e5f"),
        CreatedAt = new DateTime(1),
        UpdatedAt = new DateTime(2),
        Stops =
        [
            CreateRouteStop(0, isFixed: true, PublicationStatusEnum.Accepted),
            CreateRouteStop(1, isFixed: true, PublicationStatusEnum.Proposed),
            CreateRouteStop(2, isFixed: true, PublicationStatusEnum.Unknown),
            CreateRouteStop(3, isFixed: false, PublicationStatusEnum.Accepted),
            CreateRouteStop(4, isFixed: false, PublicationStatusEnum.Accepted)
        ]
    };

    /// <summary>Assigns a distinct stable ID and display label to a stop within the sample route.</summary>
    private static Stop CreateRouteStop(int number, bool isFixed, PublicationStatusEnum status)
    {
        var stop = CreateSampleStop();
        stop.Id = new Guid($"00000000-0000-0000-0000-{number:D12}");
        stop.Name = $"stop_ID{number}";
        stop.IsFixed = isFixed;
        stop.Status = status.ToString();
        return stop;
    }
}
