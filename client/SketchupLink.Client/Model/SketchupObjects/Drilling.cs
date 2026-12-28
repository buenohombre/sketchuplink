using System.Text.Json.Serialization;

namespace SketchupLink.Client;

/// <summary>Describes one of the 6 canonical numbered faces of a Panel.</summary>
public sealed record PanelFaceInfo(
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("kind")] string Kind);

/// <summary>Canonical 1..6 numbering of Panel faces: 1..4 edges (Ш1, Ш2, В1, В2), 5..6 flat faces (Верх +Z, Низ -Z).</summary>
public static class PanelFaces
{
    public const int FrontEdge = 1; // Ш1 (-Y)
    public const int BackEdge = 2;  // Ш2 (+Y)
    public const int LeftEdge = 3;  // В1 (-X)
    public const int RightEdge = 4; // В2 (+X)
    public const int TopFace = 5;   // Верх (+Z)
    public const int BottomFace = 6; // Низ (-Z)

    public static readonly IReadOnlyList<PanelFaceInfo> All =
    [
        new(1, "Ш1", "front", "Торец Ш1 (-Y)", "edge"),
        new(2, "Ш2", "back", "Торец Ш2 (+Y)", "edge"),
        new(3, "В1", "left", "Торец В1 (-X)", "edge"),
        new(4, "В2", "right", "Торец В2 (+X)", "edge"),
        new(5, "Верх", "top", "Верхняя пласть (+Z)", "face"),
        new(6, "Низ", "bottom", "Нижняя пласть (-Z)", "face")
    ];

    public static bool IsValid(int faceNumber) => faceNumber is >= 1 and <= 6;
    public static bool IsEdge(int faceNumber) => faceNumber is >= 1 and <= 4;
    public static bool IsFlatFace(int faceNumber) => faceNumber is 5 or 6;

    public static PanelFaceInfo Get(int faceNumber) =>
        IsValid(faceNumber)
            ? All[faceNumber - 1]
            : throw new ArgumentException($"Invalid panel face number: {faceNumber}. Expected 1..6.");

    /// <summary>Returns (uMaxMm, vMaxMm, maxDepthMm) for the given numbered face of a panel.</summary>
    public static (double UMaxMm, double VMaxMm, double MaxDepthMm) GetDimensions(
        double widthMm,
        double heightMm,
        double thicknessMm,
        int faceNumber) =>
        faceNumber switch
        {
            1 or 2 => (widthMm, thicknessMm, heightMm),
            3 or 4 => (heightMm, thicknessMm, widthMm),
            5 or 6 => (widthMm, heightMm, thicknessMm),
            _ => throw new ArgumentException($"Invalid panel face number: {faceNumber}. Expected 1..6.")
        };
}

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
    [property: JsonPropertyName("holes")] IReadOnlyList<DrillingHole> Holes);
