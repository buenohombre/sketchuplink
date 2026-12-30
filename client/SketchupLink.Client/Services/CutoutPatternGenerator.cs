using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

/// <summary>
/// Generates and validates functional through-cutout shapes (corner fillets/roundings,
/// rectangular edge notches/slots for inserting other panels, corner notches, interior
/// rectangular/circular through-cutouts) on any numbered face (1..6) of a Panel,
/// anchored to a chosen base reference face adjacent to the target face.
/// </summary>
public static class CutoutPatternGenerator
{
    public const double DefaultFilletRadiusMm = 30.0;
    public const double DefaultNotchDepthMm = 50.0;
    public const double DefaultOffsetMm = 50.0;
    public const double DefaultInnerEdgeOffsetMm = 60.0;
    public const double DefaultInnerWidthMm = 100.0;
    public const double DefaultCircleRadiusMm = 30.0;
    public const int DefaultFilletSegments = 16;

    public static readonly IReadOnlySet<string> SupportedPresets = new HashSet<string>(StringComparer.Ordinal)
    {
        "corner_fillet",
        "edge_fillets",
        "all_corners_fillet",
        "edge_notch",
        "corner_notch",
        "inner_rect",
        "inner_circle",
        "custom"
    };

    public static readonly IReadOnlySet<string> ValidCorners = new HashSet<string>(StringComparer.Ordinal)
    {
        "u0_v0",
        "u1_v0",
        "u0_v1",
        "u1_v1"
    };

    public sealed record GeneratedCutout(
        string Name,
        int FaceNumber,
        int ReferenceEdge,
        string Preset,
        IReadOnlyList<CutoutShape> Shapes);

    public static GeneratedCutout Generate(PanelResponse panel, CreateCutoutRequest request)
    {
        if (!PanelFaces.IsValid(request.FaceNumber))
        {
            throw new ArgumentException($"face_number must be between 1 and 6 (got {request.FaceNumber}).");
        }

        var preset = string.IsNullOrWhiteSpace(request.Preset)
            ? "custom"
            : request.Preset.Trim().ToLowerInvariant();
        if (!SupportedPresets.Contains(preset))
        {
            throw new ArgumentException($"Unsupported cutout preset: {preset}.");
        }

        var (uBaseFace, vBaseFace) = PanelFaces.GetAxisBaseFaces(panel.Faces, request.FaceNumber);
        var referenceEdge = request.ReferenceEdge ?? vBaseFace;
        if (!PanelFaces.IsAdjacentFace(request.FaceNumber, referenceEdge))
        {
            var validList = string.Join(", ", PanelFaces.GetAdjacentFaces(request.FaceNumber));
            throw new ArgumentException(
                $"reference_edge ({referenceEdge}) must be adjacent to face {request.FaceNumber}. Expected one of: {validList}.");
        }

        if (preset == "custom" || request.Shapes is { Count: > 0 })
        {
            var explicitShapes = NormalizeShapes(request.Shapes ?? []);
            Validate(panel.WidthMm, panel.HeightMm, panel.ThicknessMm, request.FaceNumber, referenceEdge, explicitShapes);
            var customName = string.IsNullOrWhiteSpace(request.Name)
                ? DefaultName(preset, request.FaceNumber, referenceEdge, explicitShapes)
                : request.Name.Trim();
            return new GeneratedCutout(customName, request.FaceNumber, referenceEdge, preset, explicitShapes);
        }

        var (uMax, vMax, _) = PanelFaces.GetDimensions(
            panel.WidthMm, panel.HeightMm, panel.ThicknessMm, request.FaceNumber);
        var side = ResolveSide(referenceEdge, uBaseFace, vBaseFace);
        var shapes = BuildPresetShapes(panel, request, preset, side, uMax, vMax);

        Validate(panel.WidthMm, panel.HeightMm, panel.ThicknessMm, request.FaceNumber, referenceEdge, shapes);
        var name = string.IsNullOrWhiteSpace(request.Name)
            ? DefaultName(preset, request.FaceNumber, referenceEdge, shapes)
            : request.Name.Trim();

        return new GeneratedCutout(name, request.FaceNumber, referenceEdge, preset, shapes);
    }

    public static void Validate(
        double widthMm,
        double heightMm,
        double thicknessMm,
        int faceNumber,
        int referenceEdge,
        IReadOnlyList<CutoutShape> shapes)
    {
        if (!PanelFaces.IsValid(faceNumber))
        {
            throw new ArgumentException($"face_number must be between 1 and 6 (got {faceNumber}).");
        }
        if (!PanelFaces.IsAdjacentFace(faceNumber, referenceEdge))
        {
            var validList = string.Join(", ", PanelFaces.GetAdjacentFaces(faceNumber));
            throw new ArgumentException(
                $"reference_edge ({referenceEdge}) must be adjacent to face {faceNumber}. Expected one of: {validList}.");
        }
        if (shapes is null || shapes.Count == 0)
        {
            throw new ArgumentException("At least one cutout shape is required.");
        }
        if (shapes.Count > 100)
        {
            throw new ArgumentException("A single cutout cannot contain more than 100 shapes.");
        }

        var (uMax, vMax, _) = PanelFaces.GetDimensions(widthMm, heightMm, thicknessMm, faceNumber);
        const double eps = 0.01;

        for (var i = 0; i < shapes.Count; i++)
        {
            var s = shapes[i];
            var kind = s.Kind?.Trim().ToLowerInvariant();
            switch (kind)
            {
                case "fillet":
                {
                    if (string.IsNullOrWhiteSpace(s.Corner) || !ValidCorners.Contains(s.Corner))
                    {
                        throw new ArgumentException(
                            $"Shape #{i + 1}: fillet corner must be one of u0_v0, u1_v0, u0_v1, u1_v1.");
                    }
                    if (s.RadiusMm is not { } r || !double.IsFinite(r) || r < 1.0)
                    {
                        throw new ArgumentException($"Shape #{i + 1}: fillet radius_mm must be at least 1 mm.");
                    }
                    var maxR = Math.Min(uMax, vMax) - 0.5;
                    if (r > maxR)
                    {
                        throw new ArgumentException(
                            $"Shape #{i + 1}: fillet radius_mm ({r}) exceeds maximum for face {faceNumber} ({Math.Round(maxR, 1)} mm).");
                    }
                    if (s.Segments is { } seg && (seg < 4 || seg > 64))
                    {
                        throw new ArgumentException($"Shape #{i + 1}: segments must be between 4 and 64.");
                    }
                    break;
                }
                case "rect":
                {
                    if (s.UMm is not { } u || s.VMm is not { } v ||
                        s.WidthUMm is not { } wu || s.HeightVMm is not { } hv ||
                        !double.IsFinite(u) || !double.IsFinite(v) ||
                        !double.IsFinite(wu) || !double.IsFinite(hv))
                    {
                        throw new ArgumentException($"Shape #{i + 1}: rect requires finite u_mm, v_mm, width_u_mm and height_v_mm.");
                    }
                    if (wu < 1.0 || hv < 1.0)
                    {
                        throw new ArgumentException($"Shape #{i + 1}: rect width_u_mm and height_v_mm must be at least 1 mm.");
                    }
                    if (u < -eps || v < -eps || u + wu > uMax + eps || v + hv > vMax + eps)
                    {
                        throw new ArgumentException(
                            $"Shape #{i + 1}: rect [{u}..{u + wu}]×[{v}..{v + hv}] falls outside face {faceNumber} ({uMax}×{vMax} mm).");
                    }
                    if (wu >= uMax - 0.5 && hv >= vMax - 0.5)
                    {
                        throw new ArgumentException(
                            $"Shape #{i + 1}: rect cannot remove the entire panel face.");
                    }
                    if (s.CornerRadiusMm is { } cr)
                    {
                        if (!double.IsFinite(cr) || cr < 0)
                        {
                            throw new ArgumentException($"Shape #{i + 1}: corner_radius_mm must be non-negative.");
                        }
                        if (cr > Math.Min(wu, hv) / 2.0 + eps)
                        {
                            throw new ArgumentException(
                                $"Shape #{i + 1}: corner_radius_mm ({cr}) exceeds half of the smaller rect dimension.");
                        }
                    }
                    break;
                }
                case "circle":
                {
                    if (s.UMm is not { } cu || s.VMm is not { } cv || s.RadiusMm is not { } cr ||
                        !double.IsFinite(cu) || !double.IsFinite(cv) || !double.IsFinite(cr))
                    {
                        throw new ArgumentException($"Shape #{i + 1}: circle requires finite u_mm, v_mm and radius_mm.");
                    }
                    if (cr < 1.0)
                    {
                        throw new ArgumentException($"Shape #{i + 1}: circle radius_mm must be at least 1 mm.");
                    }
                    if (cu - cr < -eps || cu + cr > uMax + eps || cv - cr < -eps || cv + cr > vMax + eps)
                    {
                        throw new ArgumentException(
                            $"Shape #{i + 1}: circle at ({cu}, {cv}) R{cr} falls outside face {faceNumber} ({uMax}×{vMax} mm).");
                    }
                    break;
                }
                default:
                    throw new ArgumentException($"Shape #{i + 1}: unsupported cutout shape kind '{s.Kind}'. Expected fillet, rect or circle.");
            }
        }
    }

    public static IReadOnlyList<CutoutShape> NormalizeShapes(IReadOnlyList<CutoutShape> shapes) =>
        shapes.Select(s =>
        {
            var kind = (s.Kind ?? string.Empty).Trim().ToLowerInvariant();
            return kind switch
            {
                "fillet" => new CutoutShape(
                    Kind: "fillet",
                    Corner: s.Corner?.Trim().ToLowerInvariant(),
                    RadiusMm: s.RadiusMm is { } r ? Round(r) : null,
                    Segments: s.Segments ?? DefaultFilletSegments),
                "rect" => new CutoutShape(
                    Kind: "rect",
                    UMm: s.UMm is { } u ? Round(u) : null,
                    VMm: s.VMm is { } v ? Round(v) : null,
                    WidthUMm: s.WidthUMm is { } wu ? Round(wu) : null,
                    HeightVMm: s.HeightVMm is { } hv ? Round(hv) : null,
                    CornerRadiusMm: s.CornerRadiusMm is > 0 ? Round(s.CornerRadiusMm.Value) : null),
                "circle" => new CutoutShape(
                    Kind: "circle",
                    UMm: s.UMm is { } cu ? Round(cu) : null,
                    VMm: s.VMm is { } cv ? Round(cv) : null,
                    RadiusMm: s.RadiusMm is { } cr ? Round(cr) : null,
                    Segments: s.Segments ?? 32),
                _ => s with { Kind = kind }
            };
        }).ToArray();

    private enum FaceSide
    {
        V0,   // v = 0 (along U)
        VMax, // v = vMax (along U)
        U0,   // u = 0 (along V)
        UMax  // u = uMax (along V)
    }

    private static FaceSide ResolveSide(int referenceEdge, int uBaseFace, int vBaseFace)
    {
        if (referenceEdge == vBaseFace) return FaceSide.V0;
        if (referenceEdge == PanelFaces.GetOppositeFace(vBaseFace)) return FaceSide.VMax;
        if (referenceEdge == uBaseFace) return FaceSide.U0;
        return FaceSide.UMax;
    }

    private static (string StartCorner, string EndCorner) CornersOfSide(FaceSide side) => side switch
    {
        FaceSide.V0 => ("u0_v0", "u1_v0"),
        FaceSide.VMax => ("u0_v1", "u1_v1"),
        FaceSide.U0 => ("u0_v0", "u0_v1"),
        FaceSide.UMax => ("u1_v0", "u1_v1"),
        _ => ("u0_v0", "u1_v0")
    };

    private static List<CutoutShape> BuildPresetShapes(
        PanelResponse panel,
        CreateCutoutRequest request,
        string preset,
        FaceSide side,
        double uMax,
        double vMax)
    {
        var alongSpan = side is FaceSide.V0 or FaceSide.VMax ? uMax : vMax;
        var depthSpan = side is FaceSide.V0 or FaceSide.VMax ? vMax : uMax;
        var segments = request.Segments ?? DefaultFilletSegments;

        switch (preset)
        {
            case "corner_fillet":
            {
                var r = PositiveOrDefault(request.RadiusMm, DefaultFilletRadiusMm, "radius_mm");
                string corner;
                if (!string.IsNullOrWhiteSpace(request.Corner) && ValidCorners.Contains(request.Corner.Trim().ToLowerInvariant()))
                {
                    corner = request.Corner.Trim().ToLowerInvariant();
                }
                else
                {
                    var (startCorner, endCorner) = CornersOfSide(side);
                    var pos = (request.PositionMode ?? "start").Trim().ToLowerInvariant();
                    corner = pos == "end" ? endCorner : startCorner;
                }
                return [new CutoutShape("fillet", Corner: corner, RadiusMm: Round(r), Segments: segments)];
            }

            case "edge_fillets":
            {
                var r = PositiveOrDefault(request.RadiusMm, DefaultFilletRadiusMm, "radius_mm");
                var (startCorner, endCorner) = CornersOfSide(side);
                return
                [
                    new CutoutShape("fillet", Corner: startCorner, RadiusMm: Round(r), Segments: segments),
                    new CutoutShape("fillet", Corner: endCorner, RadiusMm: Round(r), Segments: segments)
                ];
            }

            case "all_corners_fillet":
            {
                var r = PositiveOrDefault(request.RadiusMm, DefaultFilletRadiusMm, "radius_mm");
                return
                [
                    new CutoutShape("fillet", Corner: "u0_v0", RadiusMm: Round(r), Segments: segments),
                    new CutoutShape("fillet", Corner: "u1_v0", RadiusMm: Round(r), Segments: segments),
                    new CutoutShape("fillet", Corner: "u0_v1", RadiusMm: Round(r), Segments: segments),
                    new CutoutShape("fillet", Corner: "u1_v1", RadiusMm: Round(r), Segments: segments)
                ];
            }

            case "edge_notch":
            {
                var notchW = PositiveOrDefault(request.WidthMm, panel.ThicknessMm, "width_mm");
                var notchD = PositiveOrDefault(request.DepthMm, DefaultNotchDepthMm, "depth_mm");
                var cornerR = NonNegativeOrDefault(request.CornerRadiusMm, 0, "corner_radius_mm");
                var mode = (request.PositionMode ?? "from_start").Trim().ToLowerInvariant();
                var offset = NonNegativeOrDefault(request.OffsetMm, DefaultOffsetMm, "offset_mm");

                var starts = ComputeAlongStarts(alongSpan, notchW, offset, mode);
                return starts.Select(s0 => MakeRectFromSide(side, uMax, vMax, s0, 0, notchW, notchD, cornerR)).ToList();
            }

            case "corner_notch":
            {
                var notchW = PositiveOrDefault(request.WidthMm, DefaultNotchDepthMm, "width_mm");
                var notchD = PositiveOrDefault(request.DepthMm, DefaultNotchDepthMm, "depth_mm");
                var cornerR = NonNegativeOrDefault(request.CornerRadiusMm, 0, "corner_radius_mm");
                var mode = (request.PositionMode ?? "start").Trim().ToLowerInvariant();

                var shapes = new List<CutoutShape>();
                if (mode is "start" or "both")
                {
                    shapes.Add(MakeRectFromSide(side, uMax, vMax, 0, 0, notchW, notchD, cornerR));
                }
                if (mode is "end" or "both")
                {
                    shapes.Add(MakeRectFromSide(side, uMax, vMax, alongSpan - notchW, 0, notchW, notchD, cornerR));
                }
                if (shapes.Count == 0)
                {
                    shapes.Add(MakeRectFromSide(side, uMax, vMax, 0, 0, notchW, notchD, cornerR));
                }
                return shapes;
            }

            case "inner_rect":
            {
                var rectW = PositiveOrDefault(request.WidthMm, DefaultInnerWidthMm, "width_mm");
                var rectD = PositiveOrDefault(request.DepthMm, panel.ThicknessMm, "depth_mm");
                var edgeOffset = PositiveOrDefault(request.EdgeOffsetMm, Math.Min(DefaultInnerEdgeOffsetMm, Math.Max(1.0, (depthSpan - rectD) / 2.0)), "edge_offset_mm");
                var cornerR = NonNegativeOrDefault(request.CornerRadiusMm, 0, "corner_radius_mm");
                var mode = (request.PositionMode ?? "center").Trim().ToLowerInvariant();
                var offset = NonNegativeOrDefault(request.OffsetMm, DefaultOffsetMm, "offset_mm");

                var starts = ComputeAlongStarts(alongSpan, rectW, offset, mode);
                return starts.Select(s0 => MakeRectFromSide(side, uMax, vMax, s0, edgeOffset, rectW, rectD, cornerR)).ToList();
            }

            case "inner_circle":
            {
                var r = PositiveOrDefault(request.RadiusMm, DefaultCircleRadiusMm, "radius_mm");
                var edgeOffset = PositiveOrDefault(request.EdgeOffsetMm, Math.Min(Math.Max(r + 20.0, DefaultInnerEdgeOffsetMm), depthSpan / 2.0), "edge_offset_mm");
                var mode = (request.PositionMode ?? "center").Trim().ToLowerInvariant();
                var offset = NonNegativeOrDefault(request.OffsetMm, Math.Max(r + 20.0, DefaultOffsetMm), "offset_mm");

                var centers = mode switch
                {
                    "from_start" => new[] { offset },
                    "from_end" => new[] { alongSpan - offset },
                    "symmetric_pair" => new[] { offset, alongSpan - offset },
                    _ => new[] { alongSpan / 2.0 }
                };

                var circleSegments = request.Segments ?? 32;
                return centers.Select(cAlong => MakeCircleFromSide(side, uMax, vMax, cAlong, edgeOffset, r, circleSegments)).ToList();
            }

            default:
                throw new ArgumentException($"Unsupported cutout preset: {preset}.");
        }
    }

    private static IReadOnlyList<double> ComputeAlongStarts(double alongSpan, double width, double offset, string mode) =>
        mode switch
        {
            "center" => [(alongSpan - width) / 2.0],
            "from_end" => [alongSpan - offset - width],
            "symmetric_pair" => [offset, alongSpan - offset - width],
            _ => [offset]
        };

    private static CutoutShape MakeRectFromSide(
        FaceSide side,
        double uMax,
        double vMax,
        double alongStart,
        double inwardStart,
        double alongSize,
        double inwardSize,
        double cornerRadius)
    {
        var (u, v, wu, hv) = side switch
        {
            FaceSide.V0 => (alongStart, inwardStart, alongSize, inwardSize),
            FaceSide.VMax => (alongStart, vMax - inwardStart - inwardSize, alongSize, inwardSize),
            FaceSide.U0 => (inwardStart, alongStart, inwardSize, alongSize),
            FaceSide.UMax => (uMax - inwardStart - inwardSize, alongStart, inwardSize, alongSize),
            _ => (alongStart, inwardStart, alongSize, inwardSize)
        };
        return new CutoutShape(
            Kind: "rect",
            UMm: Round(u),
            VMm: Round(v),
            WidthUMm: Round(wu),
            HeightVMm: Round(hv),
            CornerRadiusMm: cornerRadius > 0 ? Round(cornerRadius) : null);
    }

    private static CutoutShape MakeCircleFromSide(
        FaceSide side,
        double uMax,
        double vMax,
        double alongCenter,
        double inwardCenter,
        double radius,
        int segments)
    {
        var (u, v) = side switch
        {
            FaceSide.V0 => (alongCenter, inwardCenter),
            FaceSide.VMax => (alongCenter, vMax - inwardCenter),
            FaceSide.U0 => (inwardCenter, alongCenter),
            FaceSide.UMax => (uMax - inwardCenter, alongCenter),
            _ => (alongCenter, inwardCenter)
        };
        return new CutoutShape(
            Kind: "circle",
            UMm: Round(u),
            VMm: Round(v),
            RadiusMm: Round(radius),
            Segments: segments);
    }

    private static string DefaultName(
        string preset,
        int faceNumber,
        int referenceEdge,
        IReadOnlyList<CutoutShape> shapes)
    {
        var face = PanelFaces.Get(faceNumber);
        var refFace = PanelFaces.Get(referenceEdge);
        var first = shapes.FirstOrDefault();

        return preset switch
        {
            "corner_fillet" => $"Скругление угла R{FormatDim(first?.RadiusMm ?? 0)} ({face.Code} от {refFace.Code})",
            "edge_fillets" => $"Скругление 2 углов R{FormatDim(first?.RadiusMm ?? 0)} ({face.Code} от {refFace.Code})",
            "all_corners_fillet" => $"Скругление 4 углов R{FormatDim(first?.RadiusMm ?? 0)} ({face.Code})",
            "edge_notch" => $"Выпил на краю {FormatRectDims(first)} ({face.Code} от {refFace.Code})",
            "corner_notch" => $"Выпил угла {FormatRectDims(first)} ({face.Code} от {refFace.Code})",
            "inner_rect" => $"Сквозной паз {FormatRectDims(first)} ({face.Code} от {refFace.Code})",
            "inner_circle" => $"Круглый вырез Ø{FormatDim((first?.RadiusMm ?? 0) * 2)} ({face.Code} от {refFace.Code})",
            _ => $"Вырез ({face.Code} от {refFace.Code})"
        };
    }

    private static string FormatRectDims(CutoutShape? shape) =>
        shape is { WidthUMm: { } wu, HeightVMm: { } hv }
            ? $"{FormatDim(wu)}×{FormatDim(hv)}"
            : "";

    private static string FormatDim(double value) =>
        Math.Abs(value - Math.Round(value)) < 0.01
            ? Math.Round(value).ToString("0", System.Globalization.CultureInfo.InvariantCulture)
            : value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    private static double PositiveOrDefault(double? value, double fallback, string name)
    {
        if (value is null) return fallback;
        if (!double.IsFinite(value.Value) || value.Value <= 0)
        {
            throw new ArgumentException($"{name} must be a positive number.");
        }
        return value.Value;
    }

    private static double NonNegativeOrDefault(double? value, double fallback, string name)
    {
        if (value is null) return fallback;
        if (!double.IsFinite(value.Value) || value.Value < 0)
        {
            throw new ArgumentException($"{name} must be a non-negative number.");
        }
        return value.Value;
    }

    private static double Round(double value) => Math.Round(value, 3);
}
