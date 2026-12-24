using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class SetObjectVisibilityResponse : BridgeResponse
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("visible")]
    public bool? Visible { get; init; }
}
