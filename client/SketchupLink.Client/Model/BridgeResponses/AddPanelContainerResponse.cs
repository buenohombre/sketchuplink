using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class AddPanelContainerResponse : BridgeResponse
{
    [JsonPropertyName("object")]
    public PanelContainer? Object { get; init; }
}
