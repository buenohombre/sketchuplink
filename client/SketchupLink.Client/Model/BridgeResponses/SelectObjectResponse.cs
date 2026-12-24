using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class SelectObjectResponse : BridgeResponse
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }
}
