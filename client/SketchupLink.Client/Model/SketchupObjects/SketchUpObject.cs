using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public abstract record SketchUpObject
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("object_type")]
    public required string ObjectType { get; init; }

    [JsonPropertyName("entity_id")]
    public long EntityId { get; init; }
}
