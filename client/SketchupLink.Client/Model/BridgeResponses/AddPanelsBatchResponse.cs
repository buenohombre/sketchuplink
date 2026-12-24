using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class AddPanelsBatchResponse : BridgeResponse
{
    [JsonPropertyName("objects")]
    public List<Panel> Objects { get; init; } = [];
}
