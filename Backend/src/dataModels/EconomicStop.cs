namespace GYI.src.dataModels;

public sealed record EconomicStopInput(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId,
    string Name, string Description, decimal Latitude, decimal Longitude, decimal Price);

public sealed record EconomicStopVariant(Guid Id, Guid DepartureStopId, Guid ArrivalStopId,
    string Name, string Description, decimal Latitude, decimal Longitude, decimal Price);

public sealed record EconomicStopProposal(EconomicStopVariant Stop, Guid ItineraryId, string ItineraryTitle,
    string DepartureName, string ArrivalName, string Status);

public sealed record OpenItinerary(Guid Id, string Title);
