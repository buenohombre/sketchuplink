using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class UnloadProjectResponse : BridgeResponse
{
    [JsonPropertyName("project_id")]
    public string? ProjectId { get; init; }

    [JsonPropertyName("container_count")]
    public int ContainerCount { get; init; }

    [JsonPropertyName("panel_count")]
    public int PanelCount { get; init; }
}
