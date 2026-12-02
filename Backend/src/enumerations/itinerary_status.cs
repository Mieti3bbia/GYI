using System.Text.Json.Serialization;

namespace GYI.src.enumerations;

/// <summary>
/// The publication state of an itinerary.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ItineraryStatus>))]
public enum ItineraryStatus
{
    /// <summary>A draft that is not yet visible to tourists.</summary>
    [JsonStringEnumMemberName("pending")]
    Pending,

    /// <summary>A published itinerary visible to tourists.</summary>
    [JsonStringEnumMemberName("confirmed")]
    Confirmed
}
