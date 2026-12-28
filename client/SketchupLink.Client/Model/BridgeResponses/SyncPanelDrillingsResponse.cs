using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class SyncPanelDrillingsResponse : BridgeResponse
{
    [JsonPropertyName("panel_id")]
    public string? PanelId { get; init; }

    [JsonPropertyName("drillings")]
    public List<Drilling> Drillings { get; init; } = [];
}
