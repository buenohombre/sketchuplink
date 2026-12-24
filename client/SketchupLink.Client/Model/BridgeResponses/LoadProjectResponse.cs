using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class LoadProjectResponse : BridgeResponse
{
    [JsonPropertyName("project_id")]
    public string? ProjectId { get; init; }

    [JsonPropertyName("objects")]
    public List<PanelContainer> Objects { get; init; } = [];
}
