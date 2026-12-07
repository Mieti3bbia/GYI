using System.Text.Json;
using System.Text.Json.Nodes;

namespace GYI.src.dataModels.interfaces;

/// <summary>
/// A domain model that can serialize itself to JSON.
/// </summary>
public interface IDataModel
{
    /// <summary>
    /// Returns the model as a JSON object.
    /// </summary>
    JsonObject GetJSONData();

    /// <summary>
    /// Returns the model as a compact JSON string.
    /// </summary>
    string GetJSONDataString() => GetJSONData().ToJsonString();

    /// <summary>
    /// Serializes a model to a JSON object using web serializer defaults.
    /// </summary>
    internal static JsonObject Serialize<T>(T model) =>
        JsonSerializer.SerializeToNode(model, JsonSerializerOptions.Web)!.AsObject();
}
