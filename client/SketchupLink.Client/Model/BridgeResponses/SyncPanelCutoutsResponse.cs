using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class SyncPanelCutoutsResponse : BridgeResponse
{
    [JsonPropertyName("panel_id")]
    public string? PanelId { get; init; }

    [JsonPropertyName("cutouts")]
    public List<Cutout> Cutouts { get; init; } = [];
}
