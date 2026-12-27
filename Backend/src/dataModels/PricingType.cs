using System.Text.Json.Serialization;

namespace GYI.src.enumerations;

/// <summary>How the operator charges for one person's participation in an experience.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PricingType>))]
public enum PricingType
{
    Free,
    Paid
}
