using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class CopyProjectPanelContainerResponse : BridgeResponse
{
    [JsonPropertyName("object")]
    public PanelContainer? Object { get; init; }
}
