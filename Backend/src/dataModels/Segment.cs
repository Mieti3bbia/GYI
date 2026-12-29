using System.Text.Json.Nodes;
using GYI.src.dataModels.interfaces;

namespace GYI.src.dataModels;

/// <summary>
/// The leg between two consecutive stops of an itinerary.
/// </summary>
/// <param name="ItineraryId">The identifier of the itinerary the segment belongs to.</param>
/// <param name="DepartureStopId">The identifier of the stop the segment departs from.</param>
/// <param name="ArrivalStopId">The identifier of the stop the segment arrives at.</param>
/// <param name="Order">The segment's one-based position within the itinerary.</param>
public sealed record Segment(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId, int Order) : IDataModel
{
    /// <summary>Whether visitors see experiences on this leg ranked by their ratings.</summary>
    public bool RankingEnabled { get; init; }

    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);
}
