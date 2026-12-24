using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class DeleteObjectResponse : BridgeResponse
{
    [JsonPropertyName("result")]
    public DeleteResult? Result { get; init; }
}
