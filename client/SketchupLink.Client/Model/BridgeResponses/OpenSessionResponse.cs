using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class OpenSessionResponse : BridgeResponse
{
    [JsonPropertyName("session_token")]
    public string? SessionToken { get; init; }
}
