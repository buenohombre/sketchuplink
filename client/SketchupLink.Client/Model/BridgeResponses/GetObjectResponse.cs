using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class GetObjectResponse : BridgeResponse
{
    [JsonPropertyName("object")]
    public SketchUpObject? Object { get; init; }
}
