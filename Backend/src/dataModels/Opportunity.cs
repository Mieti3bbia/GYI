namespace GYI.src.dataModels;

/// <summary>An eligible itinerary listed in the operator's proposal form.</summary>
/// <param name="Id">The itinerary ID used to request the route details.</param>
/// <param name="Title">The title shown in the selector.</param>
public sealed record OpenItinerary(Guid Id, string Title);

/// <summary>Operator search circle in geographic degrees and kilometres.</summary>
public sealed record ActivityArea(double Latitude, double Longitude, double RadiusKm);

/// <summary>A directed route segment intersecting the search circle.</summary>
public sealed record OpportunitySegment(Guid DepartureStopId, string DepartureName, double DepartureLat, double DepartureLon,
    Guid ArrivalStopId, string ArrivalName, double ArrivalLat, double ArrivalLon, double DistanceKm);

/// <summary>A published, open itinerary with only the matching segments, in visit order.</summary>
public sealed record Opportunity(Guid Id, string Title, IReadOnlyList<OpportunitySegment> Segments);
