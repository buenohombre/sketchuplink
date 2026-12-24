using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class MoveToContainerResponse : BridgeResponse
{
    [JsonPropertyName("object")]
    public SketchUpObject? Object { get; init; }
}
