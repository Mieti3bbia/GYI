using System.Text.Json;
using System.Text.Json.Serialization;
using GYI.src.dataModels;

namespace FYI.Controllers;

/// <summary>Destination and optional changes to the operator's current proposal.</summary>
public sealed record CopyEconomicStop(Guid ItineraryId, Guid DepartureStopId, Guid ArrivalStopId) : CancellationDeadlineInput
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CopyField<string?> Name { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CopyField<string?> Description { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CopyField<decimal?> Latitude { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CopyField<decimal?> Longitude { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CopyField<string?> PricingType { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CopyField<decimal?> Price { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CopyField<EconomicStopTimeRange?[]?> Availability { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public CopyField<int?> DurationMinutes { get; init; }

    /// <summary>Merge only editable fields. Validate the resulting proposal exactly as a new submission.</summary>
    internal ProposeEconomicStop ApplyTo(EconomicStopVariant original)
    {
        // Selecting Free resets the amount unless an explicit amount needs to be validated.
        var price = Price.Or(PricingType.Value?.Trim() == "Free" ? 0m : original.Price);
        var proposal = new ProposeEconomicStop(ItineraryId, DepartureStopId, ArrivalStopId,
            Name.Or(original.Name), Description.Or(original.Description),
            Latitude.Or(original.Latitude), Longitude.Or(original.Longitude), price,
            Availability: Availability.Or(original.Availability), DurationMinutes: DurationMinutes.Or(original.DurationMinutes))
        {
            CancellationDeadlineHours = DeadlineSpecified ? CancellationDeadlineHours : original.CancellationDeadlineHours
        };

        if (PricingType.IsSpecified) return proposal with { PricingType = PricingType.Value };
        // A price-only change uses the same legacy contract as US07.
        return Price.IsSpecified ? proposal : proposal with { PricingType = original.PricingType.ToString() };
    }
}

/// <summary>Omitted fields inherit the original. An explicit JSON null clears an optional field.</summary>
[JsonConverter(typeof(CopyFieldConverter))]
public readonly record struct CopyField<T>(T Value)
{
    public bool IsSpecified { get; } = true;
    internal T Or(T inherited) => IsSpecified ? Value : inherited;
}

/// <summary>Creates the converter for the declared value type of each optional field in a copy request.</summary>
internal sealed class CopyFieldConverter : JsonConverterFactory
{
    public override bool CanConvert(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(CopyField<>);

    public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(type.GetGenericArguments()))!;

    /// <summary>Wraps a supplied JSON value, including null, without changing its representation on the wire.</summary>
    private sealed class Converter<T> : JsonConverter<CopyField<T>>
    {
        public override CopyField<T> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            try
            {
                return new(JsonSerializer.Deserialize<T>(ref reader, options)!);
            }
            catch (JsonException error)
            {
                // Let the outer serializer report the field path (e.g. $.price) instead of the inner root.
                throw new JsonException("Formato del campo non valido.", error);
            }
        }

        public override void Write(Utf8JsonWriter writer, CopyField<T> field, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, field.Value, options);
    }
}
