using System.Text.Json;
using System.Text.Json.Serialization;

namespace SketchupLink.Client;

/// <summary>
/// One of the 6 canonical numbered faces (1..6) of a Panel, unifying face identity,
/// geometry metadata, drilling target and edge banding (for edges 1..4).
/// </summary>
public sealed record PanelFace(
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("edge_mm")] double? EdgeMm = null);

/// <summary>Edge banding update for a single numbered panel face (1..6).</summary>
public sealed record PanelFaceEdgeUpdate(
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("edge_mm")] double? EdgeMm);

/// <summary>
/// Canonical 1..6 numbering of Panel faces:
///   1: Ш1 (-Y), 2: Ш2 (+Y), 3: В1 (-X), 4: В2 (+X) — edges (торцы, may have edge_mm)
///   5: Верх (+Z), 6: Низ (-Z) — flat faces (пласти, edge_mm is always null)
/// </summary>
public static class PanelFaces
{
    public const int W1 = 1;     // Ш1 (-Y)
    public const int W2 = 2;     // Ш2 (+Y)
    public const int H1 = 3;     // В1 (-X)
    public const int H2 = 4;     // В2 (+X)
    public const int Top = 5;    // Верх (+Z)
    public const int Bottom = 6; // Низ (-Z)

    public const double MinEdgeThicknessMm = 0.1;
    public const double MaxEdgeThicknessMm = 50.0;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };

    public static readonly IReadOnlyList<PanelFace> Defaults =
    [
        new(W1, "Ш1", "Торец Ш1 (-Y)", "edge", null),
        new(W2, "Ш2", "Торец Ш2 (+Y)", "edge", null),
        new(H1, "В1", "Торец В1 (-X)", "edge", null),
        new(H2, "В2", "Торец В2 (+X)", "edge", null),
        new(Top, "Верх", "Верхняя пласть (+Z)", "face", null),
        new(Bottom, "Низ", "Нижняя пласть (-Z)", "face", null)
    ];

    public static readonly string DefaultJson = Serialize(Defaults);

    public static bool IsValid(int faceNumber) => faceNumber is >= W1 and <= Bottom;
    public static bool IsEdge(int faceNumber) => faceNumber is >= W1 and <= H2;
    public static bool IsFlatFace(int faceNumber) => faceNumber is Top or Bottom;

    public static PanelFace Get(int faceNumber) =>
        IsValid(faceNumber)
            ? Defaults[faceNumber - 1]
            : throw new ArgumentException($"Invalid panel face number: {faceNumber}. Expected 1..6.");

    public static double? GetEdgeMm(IReadOnlyList<PanelFace>? faces, int faceNumber)
    {
        if (!IsValid(faceNumber))
        {
            throw new ArgumentException($"Invalid panel face number: {faceNumber}. Expected 1..6.");
        }
        return faces?.FirstOrDefault(face => face.Number == faceNumber)?.EdgeMm;
    }

    /// <summary>Returns (uMaxMm, vMaxMm, maxDepthMm) for the given numbered face of a panel.</summary>
    public static (double UMaxMm, double VMaxMm, double MaxDepthMm) GetDimensions(
        double widthMm,
        double heightMm,
        double thicknessMm,
        int faceNumber) =>
        faceNumber switch
        {
            W1 or W2 => (widthMm, thicknessMm, heightMm),
            H1 or H2 => (heightMm, thicknessMm, widthMm),
            Top or Bottom => (widthMm, heightMm, thicknessMm),
            _ => throw new ArgumentException($"Invalid panel face number: {faceNumber}. Expected 1..6.")
        };

    /// <summary>
    /// Normalizes a collection of face objects into the canonical 6-element array (faces 1..6).
    /// </summary>
    public static IReadOnlyList<PanelFace> NormalizeFaces(IEnumerable<PanelFace>? faces)
    {
        var edges = new double?[6];
        if (faces is not null)
        {
            foreach (var face in faces)
            {
                if (face is null)
                {
                    throw new ArgumentException("Panel faces must not contain null entries.");
                }
                if (!IsValid(face.Number))
                {
                    throw new ArgumentException($"Invalid panel face number: {face.Number}. Expected 1..6.");
                }
                edges[face.Number - 1] = NormalizeEdge(face.EdgeMm, face.Number);
            }
        }

        return Defaults
            .Select((template, index) => template with { EdgeMm = edges[index] })
            .ToArray();
    }

    /// <summary>Applies partial or full edge updates onto an existing panel's faces.</summary>
    public static IReadOnlyList<PanelFace> ApplyEdgeUpdates(
        IReadOnlyList<PanelFace>? currentFaces,
        IReadOnlyList<PanelFaceEdgeUpdate>? updates)
    {
        if (updates is null)
        {
            throw new ArgumentException("faces is required.");
        }

        var normalized = NormalizeFaces(currentFaces).ToArray();
        foreach (var update in updates)
        {
            if (update is null)
            {
                throw new ArgumentException("faces must not contain null entries.");
            }
            if (!IsValid(update.Number))
            {
                throw new ArgumentException($"Invalid panel face number: {update.Number}. Expected 1..6.");
            }
            var edge = NormalizeEdge(update.EdgeMm, update.Number);
            normalized[update.Number - 1] = normalized[update.Number - 1] with { EdgeMm = edge };
        }
        return normalized;
    }

    public static double? NormalizeEdge(double? value, int faceNumber)
    {
        if (value is null)
        {
            return null;
        }
        if (!IsEdge(faceNumber))
        {
            throw new ArgumentException($"Face {faceNumber} is a flat face and cannot have edge banding.");
        }
        if (!double.IsFinite(value.Value) || value.Value < MinEdgeThicknessMm || value.Value > MaxEdgeThicknessMm)
        {
            throw new ArgumentException(
                $"Face {faceNumber}: edge_mm must be between {MinEdgeThicknessMm} and {MaxEdgeThicknessMm} mm.");
        }
        return Math.Round(value.Value, 2);
    }

    public static void ValidateEdges(
        string panelId,
        double widthMm,
        double heightMm,
        IReadOnlyList<PanelFace> faces)
    {
        var w1 = GetEdgeMm(faces, W1) ?? 0;
        var w2 = GetEdgeMm(faces, W2) ?? 0;
        var h1 = GetEdgeMm(faces, H1) ?? 0;
        var h2 = GetEdgeMm(faces, H2) ?? 0;

        if (h1 + h2 >= widthMm)
        {
            throw new ArgumentException(
                $"Panel {panelId}: combined edge banding on faces 3 (В1) and 4 (В2) must be smaller than width_mm.");
        }
        if (w1 + w2 >= heightMm)
        {
            throw new ArgumentException(
                $"Panel {panelId}: combined edge banding on faces 1 (Ш1) and 2 (Ш2) must be smaller than height_mm.");
        }
    }

    public static string Serialize(IReadOnlyList<PanelFace>? faces) =>
        JsonSerializer.Serialize(NormalizeFaces(faces), JsonOptions);

    public static IReadOnlyList<PanelFace> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Defaults;
        }
        var parsed = JsonSerializer.Deserialize<List<PanelFace>>(json, JsonOptions);
        return NormalizeFaces(parsed);
    }
}
