using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class SaveProjectResponse : BridgeResponse
{
    [JsonPropertyName("project_id")]
    public string? ProjectId { get; init; }

    [JsonPropertyName("panel_containers")]
    public List<PanelContainer> PanelContainers { get; init; } = [];
}
