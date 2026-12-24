using System.Text.Json;
using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed class SketchUpObjectJsonConverter : JsonConverter<SketchUpObject>
{
    public override SketchUpObject Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (!root.TryGetProperty("object_type", out var typeProperty))
        {
            throw new JsonException("SketchUp object is missing object_type.");
        }

        var json = root.GetRawText();
        return typeProperty.GetString() switch
        {
            "Panel" => JsonSerializer.Deserialize<Panel>(json, options)
                ?? throw new JsonException("Could not deserialize Panel."),
            "PanelContainer" => JsonSerializer.Deserialize<PanelContainer>(json, options)
                ?? throw new JsonException("Could not deserialize PanelContainer."),
            var objectType => throw new JsonException($"Unsupported SketchUp object type: {objectType}.")
        };
    }

    public override void Write(
        Utf8JsonWriter writer,
        SketchUpObject value,
        JsonSerializerOptions options)
    {
        JsonSerializer.Serialize(writer, value, value.GetType(), options);
    }
}
