using System.Text.Json.Serialization;

namespace SketchupLink.Client;

public sealed record Panel : SketchUpObject
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }

    [JsonPropertyName("x_mm")]
    public double XMm { get; init; }

    [JsonPropertyName("y_mm")]
    public double YMm { get; init; }

    [JsonPropertyName("z_mm")]
    public double ZMm { get; init; }

    [JsonPropertyName("width_mm")]
    public double WidthMm { get; init; }

    [JsonPropertyName("height_mm")]
    public double HeightMm { get; init; }

    [JsonPropertyName("thickness_mm")]
    public double ThicknessMm { get; init; }

    [JsonPropertyName("faces")]
    public IReadOnlyList<PanelFace> Faces { get; init; } = PanelFaces.Defaults;

    /// <summary>The PanelContainer of the panel; null at the model root.</summary>
    [JsonPropertyName("container_id")]
    public string? ContainerId { get; init; }

    [JsonPropertyName("origin_inch")]
    public List<double>? OriginInch { get; init; }

    [JsonPropertyName("transformation")]
    public List<double>? Transformation { get; init; }
}
