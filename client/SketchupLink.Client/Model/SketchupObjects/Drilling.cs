using System.Text.Json.Serialization;

namespace SketchupLink.Client;

/// <summary>Marking line along which drilling is performed on a specific panel face (in face 2D mm).</summary>
public sealed record DrillingLine(
    [property: JsonPropertyName("start_u_mm")] double StartUMm,
    [property: JsonPropertyName("start_v_mm")] double StartVMm,
    [property: JsonPropertyName("end_u_mm")] double EndUMm,
    [property: JsonPropertyName("end_v_mm")] double EndVMm);

/// <summary>Functional hole definition on a panel face: center (u, v), diameter, depth and kind.</summary>
public sealed record DrillingHole(
    [property: JsonPropertyName("u_mm")] double UMm,
    [property: JsonPropertyName("v_mm")] double VMm,
    [property: JsonPropertyName("diameter_mm")] double DiameterMm,
    [property: JsonPropertyName("depth_mm")] double DepthMm,
    [property: JsonPropertyName("kind")] string Kind = "custom");

/// <summary>
/// Separate Drilling domain object ("присадка") referencing a Panel and one of its numbered faces (1..6).
/// </summary>
public sealed record Drilling(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("panel_id")] string PanelId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("face_number")] int FaceNumber,
    [property: JsonPropertyName("preset")] string Preset,
    [property: JsonPropertyName("applied")] bool Applied,
    [property: JsonPropertyName("position")] int Position,
    [property: JsonPropertyName("line")] DrillingLine Line,
    [property: JsonPropertyName("holes")] IReadOnlyList<DrillingHole> Holes,
    [property: JsonPropertyName("reference_edge")] int? ReferenceEdge = null,
    [property: JsonPropertyName("edge_offset_mm")] double? EdgeOffsetMm = null);
