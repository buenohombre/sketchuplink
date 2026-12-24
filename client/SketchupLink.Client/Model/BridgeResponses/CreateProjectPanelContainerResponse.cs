using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class CreateProjectPanelContainerResponse : BridgeResponse
{
    [JsonPropertyName("object")]
    public PanelContainer? Object { get; init; }
}
