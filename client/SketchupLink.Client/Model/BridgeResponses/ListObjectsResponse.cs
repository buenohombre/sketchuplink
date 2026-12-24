using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class ListObjectsResponse : BridgeResponse
{
    [JsonPropertyName("objects")]
    public List<SketchUpObject> Objects { get; init; } = [];
}
