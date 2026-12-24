using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed record DeleteResult
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("deleted")]
    public bool Deleted { get; init; }
}
