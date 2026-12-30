using System.Text.Json.Serialization;

namespace SketchupLink.Client;

/// <summary>
/// Functional definition of a single through-cutout shape on a panel face (in base-relative 2D mm).
/// Supported kinds:
///   - "fillet": corner rounding at one of the 4 face corners ("u0_v0", "u1_v0", "u0_v1", "u1_v1") with RadiusMm.
///   - "rect": rectangular through-cutout (edge notch, corner notch, or interior slot) at [UMm..UMm+WidthUMm] x [VMm..VMm+HeightVMm],
///             optionally with CornerRadiusMm on interior corners.
///   - "circle": circular through-cutout centered at (UMm, VMm) with RadiusMm.
/// </summary>
public sealed record CutoutShape(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("corner")] string? Corner = null,
    [property: JsonPropertyName("u_mm")] double? UMm = null,
    [property: JsonPropertyName("v_mm")] double? VMm = null,
    [property: JsonPropertyName("width_u_mm")] double? WidthUMm = null,
    [property: JsonPropertyName("height_v_mm")] double? HeightVMm = null,
    [property: JsonPropertyName("radius_mm")] double? RadiusMm = null,
    [property: JsonPropertyName("corner_radius_mm")] double? CornerRadiusMm = null,
    [property: JsonPropertyName("segments")] int? Segments = null);

/// <summary>
/// Separate Cutout domain object ("вырез" — сквозные скругления, пазы, выпилы) referencing a Panel,
/// a target numbered face (1..6) where the cutout drawing is defined, and a base reference face (1..6)
/// from which the cutout drawing is anchored/measured.
/// </summary>
public sealed record Cutout(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("panel_id")] string PanelId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("face_number")] int FaceNumber,
    [property: JsonPropertyName("reference_edge")] int ReferenceEdge,
    [property: JsonPropertyName("preset")] string Preset,
    [property: JsonPropertyName("applied")] bool Applied,
    [property: JsonPropertyName("position")] int Position,
    [property: JsonPropertyName("shapes")] IReadOnlyList<CutoutShape> Shapes);
