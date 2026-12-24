using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class GetSelectedPanelContainerResponse : BridgeResponse
{
    [JsonPropertyName("object")]
    public PanelContainer? Object { get; init; }
}
