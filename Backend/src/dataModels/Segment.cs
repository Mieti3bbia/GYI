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
    // // interface method
    //     public JsonObject GetJSONData()
    //     {
    //         return new JsonObject
    //         {
    //             ["itinerary_stop_records"] = new JsonArray
    //             {
    //                 new JsonObject
    //                 {
    //                     // there is no segment ID because the segments are not stored in the database;
    //                     // we are extracting the information of two distinct 'itinerary_stop' records.
    //                     ["itinerary_id"] = ItineraryId,
    //                     ["stop_id"] = DepartureStop.StopID,
    //                     ["order"] = Order
    //                 },
    //                 new JsonObject
    //                 {
    //                     ["itinerary_id"] = ItineraryId,
    //                     ["stop_id"] = ArrivalStop.StopID,
    //                     ["order"] = Order + 1
    //                 }
    //             }
    //         };
    //     }
    
    /// <inheritdoc/>
    public JsonObject GetJSONData() => IDataModel.Serialize(this);
}
