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
    [property: JsonPropertyName("edge_mm")] double? EdgeMm = null,
    [property: JsonPropertyName("is_base")] bool IsBase = false);

/// <summary>Edge banding update for a single numbered panel face (1..6).</summary>
public sealed record PanelFaceEdgeUpdate(
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("edge_mm")] double? EdgeMm);

/// <summary>
/// Canonical 1..6 numbering of Panel faces:
///   1: Ш1 (-Y), 2: Ш2 (+Y), 3: В1 (-X), 4: В2 (+X) — edges (торцы, may have edge_mm)
///   5: Верх (+Z), 6: Низ (-Z) — flat faces (пласти, edge_mm is always null)
///
/// Base datum faces (exactly one active per opposing pair):
///   Height (Y): 1: Ш1 (default) or 2: Ш2
///   Width  (X): 3: В1 (default) or 4: В2
///   Thick  (Z): 6: Низ (default) or 5: Верх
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
        new(W1, "Ш1", "Торец Ш1 (-Y)", "edge", null, IsBase: true),
        new(W2, "Ш2", "Торец Ш2 (+Y)", "edge", null, IsBase: false),
        new(H1, "В1", "Торец В1 (-X)", "edge", null, IsBase: true),
        new(H2, "В2", "Торец В2 (+X)", "edge", null, IsBase: false),
        new(Top, "Верх", "Верхняя пласть (+Z)", "face", null, IsBase: false),
        new(Bottom, "Низ", "Нижняя пласть (-Z)", "face", null, IsBase: true)
    ];

    public static readonly string DefaultJson = Serialize(Defaults);

    public static bool IsValid(int faceNumber) => faceNumber is >= W1 and <= Bottom;
    public static bool IsEdge(int faceNumber) => faceNumber is >= W1 and <= H2;
    public static bool IsFlatFace(int faceNumber) => faceNumber is Top or Bottom;

    public static int GetOppositeFace(int faceNumber) => faceNumber switch
    {
        W1 => W2,
        W2 => W1,
        H1 => H2,
        H2 => H1,
        Top => Bottom,
        Bottom => Top,
        _ => throw new ArgumentException($"Invalid panel face number: {faceNumber}. Expected 1..6.")
    };

    /// <summary>Returns the 4 numbered faces adjacent to <paramref name="faceNumber"/> (valid base faces for drawings on this face).</summary>
    public static IReadOnlyList<int> GetAdjacentFaces(int faceNumber) => faceNumber switch
    {
        Top or Bottom => [W1, W2, H1, H2],
        W1 or W2 => [H1, H2, Top, Bottom],
        H1 or H2 => [W1, W2, Top, Bottom],
        _ => throw new ArgumentException($"Invalid panel face number: {faceNumber}. Expected 1..6.")
    };

    public static bool IsAdjacentFace(int faceNumber, int candidateBaseFace) =>
        IsValid(faceNumber) &&
        IsValid(candidateBaseFace) &&
        candidateBaseFace != faceNumber &&
        candidateBaseFace != GetOppositeFace(faceNumber);

    public static int GetBaseFaceForWidth(IReadOnlyList<PanelFace>? faces)
    {
        var hasH1 = faces?.Any(f => f.Number == H1 && f.IsBase) == true;
        var hasH2 = faces?.Any(f => f.Number == H2 && f.IsBase) == true;
        return hasH2 && !hasH1 ? H2 : H1;
    }

    public static int GetBaseFaceForHeight(IReadOnlyList<PanelFace>? faces)
    {
        var hasW1 = faces?.Any(f => f.Number == W1 && f.IsBase) == true;
        var hasW2 = faces?.Any(f => f.Number == W2 && f.IsBase) == true;
        return hasW2 && !hasW1 ? W2 : W1;
    }

    public static int GetBaseFaceForThickness(IReadOnlyList<PanelFace>? faces)
    {
        var hasBottom = faces?.Any(f => f.Number == Bottom && f.IsBase) == true;
        var hasTop = faces?.Any(f => f.Number == Top && f.IsBase) == true;
        return hasTop && !hasBottom ? Top : Bottom;
    }

    /// <summary>
    /// Returns (uBaseFaceNumber, vBaseFaceNumber) — the panel's active base faces
    /// from which U and V coordinates are measured on <paramref name="faceNumber"/>.
    /// </summary>
    public static (int UBaseFace, int VBaseFace) GetAxisBaseFaces(IReadOnlyList<PanelFace>? faces, int faceNumber)
    {
        var baseW = GetBaseFaceForWidth(faces);
        var baseH = GetBaseFaceForHeight(faces);
        var baseT = GetBaseFaceForThickness(faces);
        return faceNumber switch
        {
            W1 or W2 => (baseW, baseT),
            H1 or H2 => (baseH, baseT),
            Top or Bottom => (baseW, baseH),
            _ => throw new ArgumentException($"Invalid panel face number: {faceNumber}. Expected 1..6.")
        };
    }

    public static bool BaseFacesChanged(IReadOnlyList<PanelFace>? oldFaces, IReadOnlyList<PanelFace>? newFaces) =>
        GetBaseFaceForWidth(oldFaces) != GetBaseFaceForWidth(newFaces) ||
        GetBaseFaceForHeight(oldFaces) != GetBaseFaceForHeight(newFaces) ||
        GetBaseFaceForThickness(oldFaces) != GetBaseFaceForThickness(newFaces);

    /// <summary>
    /// Computes the normalized base-face reference edge and offset for a flat-face (5/6) drilling
    /// strictly from the panel's active base faces (baseW or baseH).
    /// </summary>
    public static (int? ReferenceEdge, double? EdgeOffsetMm) NormalizeFlatDrillingBaseReference(
        IReadOnlyList<PanelFace>? faces,
        int faceNumber,
        DrillingLine line)
    {
        if (!IsFlatFace(faceNumber) || line is null)
        {
            return (null, null);
        }

        var du = Math.Abs(line.EndUMm - line.StartUMm);
        var dv = Math.Abs(line.EndVMm - line.StartVMm);
        if (dv < 0.05 && du > 0.5)
        {
            var offset = Math.Round((line.StartVMm + line.EndVMm) / 2.0, 3);
            return (GetBaseFaceForHeight(faces), offset);
        }
        if (du < 0.05 && dv > 0.5)
        {
            var offset = Math.Round((line.StartUMm + line.EndUMm) / 2.0, 3);
            return (GetBaseFaceForWidth(faces), offset);
        }
        return (null, null);
    }

    /// <summary>
    /// Transforms a drilling's line and hole coordinates when a panel's base faces change
    /// so every physical 3D hole stays at the exact same position on the panel.
    /// </summary>
    public static (DrillingLine Line, IReadOnlyList<DrillingHole> Holes, int? ReferenceEdge, double? EdgeOffsetMm)
        TransformDrillingForBaseChange(
            double widthMm,
            double heightMm,
            double thicknessMm,
            IReadOnlyList<PanelFace>? oldFaces,
            IReadOnlyList<PanelFace>? newFaces,
            int faceNumber,
            DrillingLine line,
            IReadOnlyList<DrillingHole> holes)
    {
        var flipW = GetBaseFaceForWidth(oldFaces) != GetBaseFaceForWidth(newFaces);
        var flipH = GetBaseFaceForHeight(oldFaces) != GetBaseFaceForHeight(newFaces);
        var flipT = GetBaseFaceForThickness(oldFaces) != GetBaseFaceForThickness(newFaces);

        var (uMax, vMax, _) = GetDimensions(widthMm, heightMm, thicknessMm, faceNumber);
        var flipU = faceNumber is W1 or W2 or Top or Bottom ? flipW : flipH;
        var flipV = faceNumber is Top or Bottom ? flipH : flipT;

        var su = flipU ? Math.Round(uMax - line.StartUMm, 3) : line.StartUMm;
        var eu = flipU ? Math.Round(uMax - line.EndUMm, 3) : line.EndUMm;
        var sv = flipV ? Math.Round(vMax - line.StartVMm, 3) : line.StartVMm;
        var ev = flipV ? Math.Round(vMax - line.EndVMm, 3) : line.EndVMm;

        // Keep axis-aligned marking lines oriented from 0 toward max along the spanning axis.
        if (Math.Abs(sv - ev) < 0.05 && su > eu)
        {
            (su, eu) = (eu, su);
        }
        else if (Math.Abs(su - eu) < 0.05 && sv > ev)
        {
            (sv, ev) = (ev, sv);
        }

        var newLine = new DrillingLine(su, sv, eu, ev);
        var newHoles = holes.Select(h => new DrillingHole(
            flipU ? Math.Round(uMax - h.UMm, 3) : h.UMm,
            flipV ? Math.Round(vMax - h.VMm, 3) : h.VMm,
            h.DiameterMm,
            h.DepthMm,
            h.Kind)).ToArray();

        var (refEdge, edgeOffset) = NormalizeFlatDrillingBaseReference(newFaces, faceNumber, newLine);
        return (newLine, newHoles, refEdge, edgeOffset);
    }

    /// <summary>
    /// Transforms a cutout's shapes when a panel's base faces change so every physical 3D
    /// through-cutout stays at the exact same physical position on the panel.
    /// </summary>
    public static IReadOnlyList<CutoutShape> TransformCutoutShapesForBaseChange(
        double widthMm,
        double heightMm,
        double thicknessMm,
        IReadOnlyList<PanelFace>? oldFaces,
        IReadOnlyList<PanelFace>? newFaces,
        int faceNumber,
        IReadOnlyList<CutoutShape> shapes)
    {
        var flipW = GetBaseFaceForWidth(oldFaces) != GetBaseFaceForWidth(newFaces);
        var flipH = GetBaseFaceForHeight(oldFaces) != GetBaseFaceForHeight(newFaces);
        var flipT = GetBaseFaceForThickness(oldFaces) != GetBaseFaceForThickness(newFaces);

        var (uMax, vMax, _) = GetDimensions(widthMm, heightMm, thicknessMm, faceNumber);
        var flipU = faceNumber is W1 or W2 or Top or Bottom ? flipW : flipH;
        var flipV = faceNumber is Top or Bottom ? flipH : flipT;

        if (!flipU && !flipV)
        {
            return shapes;
        }

        return shapes.Select(shape => shape.Kind switch
        {
            "fillet" => shape with { Corner = FlipCorner(shape.Corner, flipU, flipV) },
            "rect" => shape with
            {
                UMm = flipU && shape.UMm is { } u && shape.WidthUMm is { } wu
                    ? Math.Round(uMax - (u + wu), 3)
                    : shape.UMm,
                VMm = flipV && shape.VMm is { } v && shape.HeightVMm is { } hv
                    ? Math.Round(vMax - (v + hv), 3)
                    : shape.VMm
            },
            "circle" => shape with
            {
                UMm = flipU && shape.UMm is { } cu ? Math.Round(uMax - cu, 3) : shape.UMm,
                VMm = flipV && shape.VMm is { } cv ? Math.Round(vMax - cv, 3) : shape.VMm
            },
            _ => shape
        }).ToArray();
    }

    private static string? FlipCorner(string? corner, bool flipU, bool flipV)
    {
        if (string.IsNullOrWhiteSpace(corner)) return corner;
        var isU1 = corner is "u1_v0" or "u1_v1";
        var isV1 = corner is "u0_v1" or "u1_v1";
        if (flipU) isU1 = !isU1;
        if (flipV) isV1 = !isV1;
        return (isU1, isV1) switch
        {
            (false, false) => "u0_v0",
            (true, false) => "u1_v0",
            (false, true) => "u0_v1",
            (true, true) => "u1_v1"
        };
    }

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
    /// Normalizes a collection of face objects into the canonical 6-element array (faces 1..6),
    /// ensuring exactly one base face is active per opposing pair (default: 1·Ш1, 3·В1, 6·Низ).
    /// </summary>
    public static IReadOnlyList<PanelFace> NormalizeFaces(IEnumerable<PanelFace>? faces)
    {
        var edges = new double?[6];
        var rawBase = new bool[6];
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
                rawBase[face.Number - 1] = face.IsBase;
            }
        }

        var baseH = rawBase[W2 - 1] && !rawBase[W1 - 1] ? W2 : W1;
        var baseW = rawBase[H2 - 1] && !rawBase[H1 - 1] ? H2 : H1;
        var baseT = rawBase[Top - 1] && !rawBase[Bottom - 1] ? Top : Bottom;

        return Defaults
            .Select((template, index) =>
            {
                var num = index + 1;
                var isBase = num == baseH || num == baseW || num == baseT;
                return template with { EdgeMm = edges[index], IsBase = isBase };
            })
            .ToArray();
    }

    /// <summary>Applies edge banding updates and/or base face changes onto an existing panel's faces.</summary>
    public static IReadOnlyList<PanelFace> ApplyUpdates(
        IReadOnlyList<PanelFace>? currentFaces,
        IReadOnlyList<PanelFaceEdgeUpdate>? edgeUpdates,
        IReadOnlyList<int>? baseFaces = null)
    {
        if (edgeUpdates is null && baseFaces is null)
        {
            throw new ArgumentException("faces or base_faces is required.");
        }

        var normalized = NormalizeFaces(currentFaces).ToArray();
        if (edgeUpdates is not null)
        {
            foreach (var update in edgeUpdates)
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
        }

        if (baseFaces is not null)
        {
            foreach (var faceNumber in baseFaces)
            {
                if (!IsValid(faceNumber))
                {
                    throw new ArgumentException($"Invalid base face number: {faceNumber}. Expected 1..6.");
                }
                var opposite = GetOppositeFace(faceNumber);
                normalized[faceNumber - 1] = normalized[faceNumber - 1] with { IsBase = true };
                normalized[opposite - 1] = normalized[opposite - 1] with { IsBase = false };
            }
        }

        return NormalizeFaces(normalized);
    }

    /// <summary>Applies partial or full edge updates onto an existing panel's faces.</summary>
    public static IReadOnlyList<PanelFace> ApplyEdgeUpdates(
        IReadOnlyList<PanelFace>? currentFaces,
        IReadOnlyList<PanelFaceEdgeUpdate>? updates) =>
        ApplyUpdates(currentFaces, updates, baseFaces: null);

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
