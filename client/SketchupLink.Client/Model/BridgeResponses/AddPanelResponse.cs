using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class AddPanelResponse : BridgeResponse
{
    [JsonPropertyName("object")]
    public Panel? Object { get; init; }
}
