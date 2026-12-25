using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class RotatePanelResponse : BridgeResponse
{
    [JsonPropertyName("object")]
    public SketchUpObject? Object { get; init; }
}
