using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

/// <summary>
/// Generates functional drilling lines and holes for Hettich Rastex 15, dowels (шканты),
/// and System Master 32 (базовый модуль + Т-линейки) on any numbered face (1..6) of a Panel.
/// </summary>
public static class DrillingPatternGenerator
{
    public const double DefaultMaster32StepMm = 32.0;
    public const double DefaultTRulerOffsetMm = 37.0;

    // Hettich Rastex 15 defaults (34 mm connecting bolt / DU 321)
    public const double Rastex15CamDiameterMm = 15.0;
    public const double Rastex15CamDepthMm = 13.0;
    public const double Rastex15CamEdgeOffsetMm = 34.0;
    public const double Rastex15EdgeBoreDiameterMm = 8.0;
    public const double Rastex15EdgeBoreDepthMm = 34.0;
    public const double Rastex15BoltDiameterMm = 5.0;
    public const double Rastex15BoltDepthMm = 11.5;

    // Standard wooden dowel (шкант Ø8) defaults
    public const double DowelDiameterMm = 8.0;
    public const double DowelFaceDepthMm = 12.0;
    public const double DowelEdgeDepthMm = 22.0;

    // Master 32 shelf pin / system row defaults
    public const double System32RowDiameterMm = 5.0;
    public const double System32RowDepthMm = 12.0;

    public static readonly IReadOnlySet<string> SupportedPresets = new HashSet<string>(StringComparer.Ordinal)
    {
        "rastex15_cam",
        "rastex15_edge",
        "rastex15_bolt",
        "dowel_face",
        "dowel_edge",
        "master32_rastex_dowel_edge",
        "master32_rastex_dowel_face",
        "master32_row",
        "custom"
    };

    public sealed record GeneratedDrilling(
        string Name,
        int FaceNumber,
        string Preset,
        DrillingLine Line,
        IReadOnlyList<DrillingHole> Holes,
        int? ReferenceEdge = null,
        double? EdgeOffsetMm = null);

    public static IReadOnlyList<GeneratedDrilling> Generate(PanelResponse panel, CreateDrillingRequest request)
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
            throw new ArgumentException($"Unsupported drilling preset: {preset}.");
        }

        // If explicit custom holes are supplied, use them directly (with optional line).
        if (preset == "custom" || (request.Holes is { Count: > 0 } && request.Line is not null))
        {
            var custom = BuildExplicit(panel, request, preset);
            return [custom];
        }

        var primary = BuildFromPreset(panel, request, preset);
        var results = new List<GeneratedDrilling> { primary };

        // Convenience for Hettich Rastex 15 cam on a flat face (5/6):
        // optionally create the companion Ø8x34 edge entry drilling on the nearest edge (1..4).
        if (preset == "rastex15_cam" && request.CreatePairedEdgeDrilling == true)
        {
            var baseW = PanelFaces.GetBaseFaceForWidth(panel.Faces);
            var baseH = PanelFaces.GetBaseFaceForHeight(panel.Faces);
            var refEdge = request.ReferenceEdge ?? baseH;
            if (!PanelFaces.IsEdge(refEdge))
            {
                throw new ArgumentException("reference_edge must be 1..4 when creating a paired edge drilling.");
            }

            var rawOffset = request.EdgeOffsetMm ?? Rastex15CamEdgeOffsetMm;
            int pairedEdge;
            double pairedDepth;
            if (refEdge is PanelFaces.W1 or PanelFaces.W2)
            {
                var vFromBase = refEdge == baseH ? rawOffset : panel.HeightMm - rawOffset;
                pairedEdge = vFromBase <= panel.HeightMm / 2.0 ? baseH : PanelFaces.GetOppositeFace(baseH);
                pairedDepth = Math.Min(vFromBase, panel.HeightMm - vFromBase);
            }
            else
            {
                var uFromBase = refEdge == baseW ? rawOffset : panel.WidthMm - rawOffset;
                pairedEdge = uFromBase <= panel.WidthMm / 2.0 ? baseW : PanelFaces.GetOppositeFace(baseW);
                pairedDepth = Math.Min(uFromBase, panel.WidthMm - uFromBase);
            }

            var edgeRequest = request with
            {
                Name = string.IsNullOrWhiteSpace(request.Name) ? null : $"{request.Name.Trim()} (торец)",
                FaceNumber = pairedEdge,
                Preset = "rastex15_edge",
                ReferenceEdge = null,
                EdgeOffsetMm = null,
                DiameterMm = request.PairedEdgeDiameterMm ?? Rastex15EdgeBoreDiameterMm,
                DepthMm = pairedDepth > 1.0 ? Round(pairedDepth) : Rastex15EdgeBoreDepthMm,
                CreatePairedEdgeDrilling = false
            };
            results.Add(BuildFromPreset(panel, edgeRequest, "rastex15_edge"));
        }

        return results;
    }

    public static void Validate(
        double widthMm,
        double heightMm,
        double thicknessMm,
        int faceNumber,
        DrillingLine line,
        IReadOnlyList<DrillingHole> holes)
    {
        if (!PanelFaces.IsValid(faceNumber))
        {
            throw new ArgumentException($"face_number must be between 1 and 6 (got {faceNumber}).");
        }
        if (line is null)
        {
            throw new ArgumentException("line is required.");
        }
        if (!double.IsFinite(line.StartUMm) || !double.IsFinite(line.StartVMm) ||
            !double.IsFinite(line.EndUMm) || !double.IsFinite(line.EndVMm))
        {
            throw new ArgumentException("line coordinates must be finite numbers.");
        }
        if (holes is null || holes.Count == 0)
        {
            throw new ArgumentException("At least one hole is required.");
        }
        if (holes.Count > 200)
        {
            throw new ArgumentException("A single drilling cannot contain more than 200 holes.");
        }

        var (uMax, vMax, maxDepth) = PanelFaces.GetDimensions(widthMm, heightMm, thicknessMm, faceNumber);
        for (var i = 0; i < holes.Count; i++)
        {
            var hole = holes[i];
            if (!double.IsFinite(hole.UMm) || !double.IsFinite(hole.VMm) ||
                !double.IsFinite(hole.DiameterMm) || !double.IsFinite(hole.DepthMm))
            {
                throw new ArgumentException($"Hole #{i + 1}: all numeric parameters must be finite.");
            }
            if (hole.DiameterMm <= 0 || hole.DiameterMm > 200)
            {
                throw new ArgumentException($"Hole #{i + 1}: diameter_mm must be between 0 and 200 mm.");
            }
            if (hole.DepthMm <= 0 || hole.DepthMm > maxDepth + 0.01)
            {
                throw new ArgumentException(
                    $"Hole #{i + 1}: depth_mm ({hole.DepthMm}) exceeds face max depth ({maxDepth} mm).");
            }
            var r = hole.DiameterMm / 2.0;
            if (hole.UMm < r || hole.UMm > uMax - r || hole.VMm < r || hole.VMm > vMax - r)
            {
                throw new ArgumentException(
                    $"Hole #{i + 1} at ({hole.UMm}, {hole.VMm}) Ø{hole.DiameterMm} falls outside face {faceNumber} ({uMax}×{vMax} mm).");
            }
        }
    }

    private static GeneratedDrilling BuildExplicit(
        PanelResponse panel,
        CreateDrillingRequest request,
        string preset)
    {
        var holes = request.Holes ?? [];
        if (holes.Count == 0)
        {
            throw new ArgumentException("Custom drilling requires at least one hole.");
        }

        var line = request.Line ?? InferLineFromHoles(holes);
        Validate(panel.WidthMm, panel.HeightMm, panel.ThicknessMm, request.FaceNumber, line, holes);

        var (referenceEdge, edgeOffsetMm) = PanelFaces.NormalizeFlatDrillingBaseReference(
            panel.Faces, request.FaceNumber, line);

        var face = PanelFaces.Get(request.FaceNumber);
        var name = string.IsNullOrWhiteSpace(request.Name)
            ? $"Присадка — грань {face.Number} ({face.Code})"
            : request.Name.Trim();
        return new GeneratedDrilling(name, request.FaceNumber, preset, line, NormalizeHoles(holes), referenceEdge, edgeOffsetMm);
    }

    private static GeneratedDrilling BuildFromPreset(
        PanelResponse panel,
        CreateDrillingRequest request,
        string preset)
    {
        var faceNumber = request.FaceNumber;
        var isEdgeFace = PanelFaces.IsEdge(faceNumber);
        ValidatePresetFaceCompatibility(preset, faceNumber);

        var (uMax, vMax, maxDepth) = PanelFaces.GetDimensions(
            panel.WidthMm, panel.HeightMm, panel.ThicknessMm, faceNumber);

        var stepMm = PositiveOrDefault(request.StepMm, DefaultMaster32StepMm, "step_mm");
        var startOffsetMm = NonNegativeOrDefault(request.StartOffsetMm, DefaultTRulerOffsetMm, "start_offset_mm");
        var endOffsetMm = NonNegativeOrDefault(request.EndOffsetMm, startOffsetMm, "end_offset_mm");
        var layoutMode = string.IsNullOrWhiteSpace(request.LayoutMode)
            ? DefaultLayoutMode(preset)
            : request.LayoutMode.Trim().ToLowerInvariant();
        var rastexFirst = request.RastexFirst ?? true;

        // Compute the 1D span along the drilling line and a mapper s -> (u, v) on the face.
        double spanLength;
        DrillingLine line;
        Func<double, (double U, double V)> pointAt;
        int? referenceEdge = null;
        double? edgeOffsetMm = null;

        if (isEdgeFace)
        {
            var vCenter = request.ThicknessOffsetMm ?? (panel.ThicknessMm / 2.0);
            spanLength = uMax;
            line = new DrillingLine(0, Round(vCenter), Round(uMax), Round(vCenter));
            pointAt = s => (Round(s), Round(vCenter));
        }
        else
        {
            var baseW = PanelFaces.GetBaseFaceForWidth(panel.Faces);
            var baseH = PanelFaces.GetBaseFaceForHeight(panel.Faces);
            var refEdge = request.ReferenceEdge ?? baseH;
            if (!PanelFaces.IsEdge(refEdge))
            {
                throw new ArgumentException("reference_edge must be 1 (Ш1), 2 (Ш2), 3 (В1) or 4 (В2).");
            }

            var defaultEdgeOffset = preset switch
            {
                "rastex15_cam" => Rastex15CamEdgeOffsetMm,
                "master32_row" => DefaultTRulerOffsetMm,
                _ => panel.ThicknessMm / 2.0
            };
            var edgeOffset = PositiveOrDefault(request.EdgeOffsetMm, defaultEdgeOffset, "edge_offset_mm");

            if (refEdge == baseH || refEdge == PanelFaces.GetOppositeFace(baseH))
            {
                var vFromBase = refEdge == baseH ? edgeOffset : panel.HeightMm - edgeOffset;
                var v = Round(vFromBase);
                spanLength = panel.WidthMm;
                line = new DrillingLine(0, v, Round(panel.WidthMm), v);
                pointAt = s => (Round(s), v);
                referenceEdge = baseH;
                edgeOffsetMm = v;
            }
            else
            {
                var uFromBase = refEdge == baseW ? edgeOffset : panel.WidthMm - edgeOffset;
                var u = Round(uFromBase);
                spanLength = panel.HeightMm;
                line = new DrillingLine(u, 0, u, Round(panel.HeightMm));
                pointAt = s => (u, Round(s));
                referenceEdge = baseW;
                edgeOffsetMm = u;
            }
        }

        // Override line if explicitly provided
        if (request.Line is not null)
        {
            line = request.Line;
            var dx = line.EndUMm - line.StartUMm;
            var dy = line.EndVMm - line.StartVMm;
            spanLength = Math.Sqrt(dx * dx + dy * dy);
            if (spanLength < 1.0)
            {
                throw new ArgumentException("Explicit line length must be at least 1 mm.");
            }
            var ux = dx / spanLength;
            var uy = dy / spanLength;
            pointAt = s => (Round(line.StartUMm + ux * s), Round(line.StartVMm + uy * s));

            (referenceEdge, edgeOffsetMm) = PanelFaces.NormalizeFlatDrillingBaseReference(
                panel.Faces, faceNumber, line);
        }

        var holes = BuildPresetHoles(
            preset,
            spanLength,
            maxDepth,
            startOffsetMm,
            endOffsetMm,
            stepMm,
            layoutMode,
            request.Count,
            rastexFirst,
            request.DiameterMm,
            request.DepthMm,
            request.DowelDiameterMm,
            request.DowelDepthMm,
            pointAt);

        Validate(panel.WidthMm, panel.HeightMm, panel.ThicknessMm, faceNumber, line, holes);
        var name = string.IsNullOrWhiteSpace(request.Name)
            ? DefaultName(preset, faceNumber, referenceEdge)
            : request.Name.Trim();

        return new GeneratedDrilling(name, faceNumber, preset, line, holes, referenceEdge, edgeOffsetMm);
    }

    private static List<DrillingHole> BuildPresetHoles(
        string preset,
        double spanLength,
        double maxDepth,
        double startOffsetMm,
        double endOffsetMm,
        double stepMm,
        string layoutMode,
        int? count,
        bool rastexFirst,
        double? diameterOverride,
        double? depthOverride,
        double? dowelDiameterOverride,
        double? dowelDepthOverride,
        Func<double, (double U, double V)> pointAt)
    {
        if (preset is "master32_rastex_dowel_edge" or "master32_rastex_dowel_face")
        {
            var isEdge = preset == "master32_rastex_dowel_edge";
            var rastexDia = PositiveOrDefault(
                diameterOverride,
                isEdge ? Rastex15EdgeBoreDiameterMm : Rastex15BoltDiameterMm,
                "diameter_mm");
            var rastexDepth = Math.Min(
                PositiveOrDefault(depthOverride, isEdge ? Rastex15EdgeBoreDepthMm : Rastex15BoltDepthMm, "depth_mm"),
                maxDepth);
            var dowelDia = PositiveOrDefault(dowelDiameterOverride, DowelDiameterMm, "dowel_diameter_mm");
            var dowelDepth = Math.Min(
                PositiveOrDefault(dowelDepthOverride, isEdge ? DowelEdgeDepthMm : DowelFaceDepthMm, "dowel_depth_mm"),
                maxDepth);
            var rastexKind = isEdge ? "rastex_edge" : "rastex_bolt";

            return BuildMaster32RastexDowelPairs(
                spanLength, startOffsetMm, endOffsetMm, stepMm, rastexFirst,
                rastexDia, rastexDepth, rastexKind, dowelDia, dowelDepth, pointAt);
        }

        var (defaultDia, defaultDepth, kind) = preset switch
        {
            "rastex15_cam" => (Rastex15CamDiameterMm, Rastex15CamDepthMm, "rastex_cam"),
            "rastex15_edge" => (Rastex15EdgeBoreDiameterMm, Rastex15EdgeBoreDepthMm, "rastex_edge"),
            "rastex15_bolt" => (Rastex15BoltDiameterMm, Rastex15BoltDepthMm, "rastex_bolt"),
            "dowel_face" => (DowelDiameterMm, DowelFaceDepthMm, "dowel"),
            "dowel_edge" => (DowelDiameterMm, DowelEdgeDepthMm, "dowel"),
            "master32_row" => (System32RowDiameterMm, System32RowDepthMm, "system32"),
            _ => (DowelDiameterMm, DowelFaceDepthMm, "custom")
        };

        var diameter = PositiveOrDefault(diameterOverride, defaultDia, "diameter_mm");
        var depth = Math.Min(PositiveOrDefault(depthOverride, defaultDepth, "depth_mm"), maxDepth);

        var positions = ComputeLinearPositions(spanLength, startOffsetMm, endOffsetMm, stepMm, layoutMode, count);
        var holes = new List<DrillingHole>(positions.Count);
        foreach (var s in positions)
        {
            var (u, v) = pointAt(s);
            holes.Add(new DrillingHole(u, v, Round(diameter), Round(depth), kind));
        }
        return holes;
    }

    /// <summary>
    /// Classic System Master 32 (базовый модуль + Т-линейка) joint layout:
    /// places a Rastex 15 + dowel pair spaced by 32 mm at each end of the line
    /// (e.g. 37 mm &amp; 69 mm from start, and L-69 mm &amp; L-37 mm from end).
    /// On wide spans (&gt;= 600 mm), an extra centered dowel/cam can be included when desired.
    /// </summary>
    private static List<DrillingHole> BuildMaster32RastexDowelPairs(
        double spanLength,
        double startOffsetMm,
        double endOffsetMm,
        double stepMm,
        bool rastexFirst,
        double rastexDia,
        double rastexDepth,
        string rastexKind,
        double dowelDia,
        double dowelDepth,
        Func<double, (double U, double V)> pointAt)
    {
        var entries = new List<(double S, double Dia, double Depth, string Kind)>();

        var sStartOuter = startOffsetMm;
        var sStartInner = startOffsetMm + stepMm;
        var sEndOuter = spanLength - endOffsetMm;
        var sEndInner = sEndOuter - stepMm;

        void AddPair(double outer, double inner)
        {
            if (rastexFirst)
            {
                entries.Add((outer, rastexDia, rastexDepth, rastexKind));
                entries.Add((inner, dowelDia, dowelDepth, "dowel"));
            }
            else
            {
                entries.Add((outer, dowelDia, dowelDepth, "dowel"));
                entries.Add((inner, rastexDia, rastexDepth, rastexKind));
            }
        }

        if (sStartInner + 16.0 <= sEndInner)
        {
            AddPair(sStartOuter, sStartInner);
            AddPair(sEndOuter, sEndInner);
        }
        else if (sStartOuter + stepMm <= sEndOuter)
        {
            // Compact panel: single Rastex + single dowel pair
            AddPair(sStartOuter, sStartInner);
        }
        else
        {
            // Very narrow panel: single centered Rastex
            entries.Add((spanLength / 2.0, rastexDia, rastexDepth, rastexKind));
        }

        entries.Sort((a, b) => a.S.CompareTo(b.S));
        var holes = new List<DrillingHole>(entries.Count);
        foreach (var (s, dia, depth, kind) in entries)
        {
            var (u, v) = pointAt(s);
            holes.Add(new DrillingHole(u, v, Round(dia), Round(depth), kind));
        }
        return holes;
    }

    private static List<double> ComputeLinearPositions(
        double spanLength,
        double startOffsetMm,
        double endOffsetMm,
        double stepMm,
        string layoutMode,
        int? count)
    {
        var positions = new List<double>();
        var usableEnd = spanLength - endOffsetMm;

        switch (layoutMode)
        {
            case "row_step32":
            {
                if (count is { } fixedCount and > 0)
                {
                    for (var i = 0; i < fixedCount; i++)
                    {
                        var s = startOffsetMm + i * stepMm;
                        if (s <= spanLength - 1.0)
                        {
                            positions.Add(s);
                        }
                    }
                }
                else
                {
                    for (var s = startOffsetMm; s <= usableEnd + 0.01; s += stepMm)
                    {
                        positions.Add(s);
                    }
                }
                break;
            }
            case "from_start":
            {
                var n = count is > 0 ? count.Value : 2;
                for (var i = 0; i < n; i++)
                {
                    positions.Add(startOffsetMm + i * stepMm);
                }
                break;
            }
            case "symmetric_with_middle":
            {
                if (usableEnd > startOffsetMm + 1.0)
                {
                    positions.Add(startOffsetMm);
                    var mid = (startOffsetMm + usableEnd) / 2.0;
                    // Snap middle hole to nearest Master 32 step from startOffsetMm if it fits cleanly
                    var snappedMid = startOffsetMm + Math.Round((mid - startOffsetMm) / stepMm) * stepMm;
                    if (snappedMid > startOffsetMm + stepMm * 0.5 && snappedMid < usableEnd - stepMm * 0.5)
                    {
                        positions.Add(snappedMid);
                    }
                    positions.Add(usableEnd);
                }
                else
                {
                    positions.Add(spanLength / 2.0);
                }
                break;
            }
            default: // "symmetric_ends"
            {
                if (count is > 2)
                {
                    // Distribute evenly or by step32 from start
                    var span = usableEnd - startOffsetMm;
                    if (span <= 0)
                    {
                        positions.Add(spanLength / 2.0);
                    }
                    else
                    {
                        for (var i = 0; i < count.Value; i++)
                        {
                            positions.Add(startOffsetMm + span * i / (count.Value - 1));
                        }
                    }
                }
                else if (usableEnd > startOffsetMm + 1.0)
                {
                    positions.Add(startOffsetMm);
                    positions.Add(usableEnd);
                }
                else
                {
                    positions.Add(spanLength / 2.0);
                }
                break;
            }
        }

        if (positions.Count == 0)
        {
            positions.Add(spanLength / 2.0);
        }
        return positions;
    }

    private static void ValidatePresetFaceCompatibility(string preset, int faceNumber)
    {
        var isEdge = PanelFaces.IsEdge(faceNumber);
        switch (preset)
        {
            case "rastex15_cam":
            case "rastex15_bolt":
            case "dowel_face":
            case "master32_rastex_dowel_face":
                if (isEdge)
                {
                    throw new ArgumentException(
                        $"Preset '{preset}' applies to a flat face (5: Верх or 6: Низ), not edge face {faceNumber}.");
                }
                break;
            case "rastex15_edge":
            case "dowel_edge":
            case "master32_rastex_dowel_edge":
                if (!isEdge)
                {
                    throw new ArgumentException(
                        $"Preset '{preset}' applies to an edge face (1..4), not flat face {faceNumber}.");
                }
                break;
        }
    }

    private static string DefaultLayoutMode(string preset) =>
        preset == "master32_row" ? "row_step32" : "symmetric_ends";

    private static string DefaultName(string preset, int faceNumber, int? referenceEdge)
    {
        var face = PanelFaces.Get(faceNumber);
        var refSuffix = referenceEdge is >= 1 and <= 4 && PanelFaces.IsFlatFace(faceNumber)
            ? $" от {PanelFaces.Get(referenceEdge.Value).Code}"
            : "";

        return preset switch
        {
            "rastex15_cam" => $"Rastex 15 чашка Ø15 ({face.Code}{refSuffix})",
            "rastex15_edge" => $"Rastex 15 ввод Ø8 ({face.Code})",
            "rastex15_bolt" => $"Rastex 15 шток Ø5 ({face.Code}{refSuffix})",
            "dowel_face" => $"Шкант Ø8 ({face.Code}{refSuffix})",
            "dowel_edge" => $"Шкант Ø8 ({face.Code})",
            "master32_rastex_dowel_edge" => $"Мастер 32: Rastex 15 + шкант ({face.Code})",
            "master32_rastex_dowel_face" => $"Мастер 32: шток + шкант ({face.Code}{refSuffix})",
            "master32_row" => $"Мастер 32: ряд шаг 32 ({face.Code}{refSuffix})",
            _ => $"Присадка ({face.Code})"
        };
    }

    private static DrillingLine InferLineFromHoles(IReadOnlyList<DrillingHole> holes)
    {
        if (holes.Count == 1)
        {
            var h = holes[0];
            return new DrillingLine(Round(h.UMm - 10), Round(h.VMm), Round(h.UMm + 10), Round(h.VMm));
        }

        var first = holes[0];
        var last = holes[^1];
        return new DrillingLine(Round(first.UMm), Round(first.VMm), Round(last.UMm), Round(last.VMm));
    }

    private static IReadOnlyList<DrillingHole> NormalizeHoles(IReadOnlyList<DrillingHole> holes) =>
        holes.Select(h => new DrillingHole(
            Round(h.UMm),
            Round(h.VMm),
            Round(h.DiameterMm),
            Round(h.DepthMm),
            string.IsNullOrWhiteSpace(h.Kind) ? "custom" : h.Kind.Trim())).ToArray();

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
