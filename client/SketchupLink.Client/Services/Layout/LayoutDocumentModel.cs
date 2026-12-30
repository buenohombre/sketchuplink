using System.Text.Json.Serialization;

namespace SketchupLink.Client.Services.Layout;

/// <summary>
/// Declarative, page-by-page 2D drawing document produced in C# and replayed verbatim by the
/// thin SketchUp LayOut Ruby renderer (and reusable in the future for direct PDF/SVG export).
/// All coordinates and dimensions are in millimetres from the page top-left origin.
/// </summary>
public sealed record LayoutRenderDocument(
    [property: JsonPropertyName("project_id")] string ProjectId,
    [property: JsonPropertyName("panel_ids")] IReadOnlyList<string> PanelIds,
    [property: JsonPropertyName("page_width_mm")] double PageWidthMm,
    [property: JsonPropertyName("page_height_mm")] double PageHeightMm,
    [property: JsonPropertyName("font_family")] string FontFamily,
    [property: JsonPropertyName("layers")] IReadOnlyList<LayoutRenderLayer> Layers,
    [property: JsonPropertyName("pages")] IReadOnlyList<LayoutRenderPage> Pages);

public sealed record LayoutRenderLayer(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name);

public sealed record LayoutRenderPage(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("entities")] IReadOnlyList<LayoutRenderEntity> Entities);

/// <summary>
/// Flat tagged drawing primitive (<c>rect</c>, <c>line</c>, <c>circle</c>, <c>text</c>,
/// <c>table</c>, <c>viewport_3d</c>). Null properties are omitted during JSON serialization.
/// </summary>
public sealed class LayoutRenderEntity
{
    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    [JsonPropertyName("layer")]
    public required string Layer { get; init; }

    [JsonPropertyName("x")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? X { get; init; }

    [JsonPropertyName("y")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Y { get; init; }

    [JsonPropertyName("w")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? W { get; init; }

    [JsonPropertyName("h")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? H { get; init; }

    [JsonPropertyName("x1")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? X1 { get; init; }

    [JsonPropertyName("y1")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Y1 { get; init; }

    [JsonPropertyName("x2")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? X2 { get; init; }

    [JsonPropertyName("y2")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Y2 { get; init; }

    [JsonPropertyName("cx")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Cx { get; init; }

    [JsonPropertyName("cy")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Cy { get; init; }

    [JsonPropertyName("r")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? R { get; init; }

    [JsonPropertyName("stroke")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Stroke { get; init; }

    [JsonPropertyName("stroke_w")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? StrokeWidth { get; init; }

    [JsonPropertyName("fill")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fill { get; init; }

    [JsonPropertyName("pattern")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Pattern { get; init; }

    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; init; }

    [JsonPropertyName("anchor")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Anchor { get; init; }

    [JsonPropertyName("size")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Size { get; init; }

    [JsonPropertyName("bold")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Bold { get; init; }

    [JsonPropertyName("color")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Color { get; init; }

    [JsonPropertyName("align")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Align { get; init; }

    [JsonPropertyName("col_widths")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? ColWidths { get; init; }

    [JsonPropertyName("row_heights")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<double>? RowHeights { get; init; }

    [JsonPropertyName("cells")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<IReadOnlyList<LayoutRenderTableCell>>? Cells { get; init; }

    [JsonPropertyName("fallback_text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FallbackText { get; init; }

    [JsonPropertyName("fallback_layer")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FallbackLayer { get; init; }
}

public sealed record LayoutRenderTableCell(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("size")] double Size,
    [property: JsonPropertyName("bold")] bool Bold,
    [property: JsonPropertyName("color")] string Color,
    [property: JsonPropertyName("align")] string Align,
    [property: JsonPropertyName("bg")] [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Bg);
