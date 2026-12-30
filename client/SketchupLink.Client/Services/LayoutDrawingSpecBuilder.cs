using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using SketchupLink.Client.Api;

namespace SketchupLink.Client.Services;

/// <summary>
/// Builds a deduplicated furniture drawing specification from a project (or container subtree):
/// panels with identical dimensions, edge banding on faces 1..4, and hole geometry on faces 1..6
/// are grouped into one drawing position with a quantity count.
/// </summary>
public static class LayoutDrawingSpecBuilder
{
    public const string DefaultPageFormat = "A4_LANDSCAPE";

    private static readonly CultureInfo RuCulture = CultureInfo.GetCultureInfo("ru-RU");

    public static LayoutDrawingSpec Build(
        ProjectResponse project,
        string? containerId = null,
        string? drawingName = null,
        LayoutCuttingOptions? cuttingOptions = null)
    {
        IReadOnlyList<PanelContainerResponse> roots;
        string defaultTitle;

        if (!string.IsNullOrWhiteSpace(containerId))
        {
            var container = project.FindContainer(containerId)
                ?? throw new PanelContainerNotFoundException(project.Id, containerId);
            roots = [container];
            defaultTitle = $"{project.Name} — {container.Name}";
        }
        else
        {
            roots = project.PanelContainers;
            defaultTitle = project.Name;
        }

        var drillingsByPanel = project.Drillings
            .GroupBy(d => d.PanelId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<DrillingResponse>)g.OrderBy(d => d.Position).ThenBy(d => d.Id, StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

        var cutoutsByPanel = project.Cutouts
            .GroupBy(c => c.PanelId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<CutoutResponse>)g.OrderBy(c => c.Position).ThenBy(c => c.Id, StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

        var flatPanels = new List<PanelOccurrence>();
        foreach (var root in roots)
        {
            CollectPanels(root, parentPath: null, flatPanels);
        }

        if (flatPanels.Count == 0)
        {
            throw new ArgumentException("В выбранном проекте нет панелей для формирования чертежа LayOut.");
        }

        var groups = new Dictionary<string, PanelGroupBuilder>(StringComparer.Ordinal);
        var orderedGroups = new List<PanelGroupBuilder>();

        foreach (var occ in flatPanels)
        {
            var panelDrillings = drillingsByPanel.GetValueOrDefault(occ.Panel.Id, []);
            var panelCutouts = cutoutsByPanel.GetValueOrDefault(occ.Panel.Id, []);
            var edges = ExtractEdges(occ.Panel);
            var baseW = PanelFaces.GetBaseFaceForWidth(occ.Panel.Faces);
            var baseH = PanelFaces.GetBaseFaceForHeight(occ.Panel.Faces);
            var baseT = PanelFaces.GetBaseFaceForThickness(occ.Panel.Faces);
            var canonicalHoles = ExtractCanonicalHoles(panelDrillings);
            var orderedHoles = ExtractOrderedHoles(panelDrillings);
            var canonicalLines = ExtractCanonicalLines(panelDrillings);
            var orderedCutouts = ExtractOrderedCutouts(panelCutouts);
            var signature = BuildSignature(occ.Panel, edges, baseW, baseH, baseT, canonicalHoles, orderedCutouts);

            if (!groups.TryGetValue(signature, out var builder))
            {
                builder = new PanelGroupBuilder(occ.Panel, edges, baseW, baseH, baseT, orderedHoles, canonicalLines, orderedCutouts);
                groups[signature] = builder;
                orderedGroups.Add(builder);
            }

            builder.AddOccurrence(occ.Panel.Id, occ.Panel.Name, occ.ContainerPath);
        }

        var uniquePanels = new List<LayoutUniquePanelSpec>(orderedGroups.Count);
        var edgeMetersByThickness = new SortedDictionary<double, double>();
        double totalAreaSqM = 0;
        int totalHoles = 0;
        int totalCutouts = 0;

        for (var i = 0; i < orderedGroups.Count; i++)
        {
            var g = orderedGroups[i];
            var position = i + 1;
            var code = $"П-{position:D2}";
            var w = Round2(g.Representative.WidthMm);
            var h = Round2(g.Representative.HeightMm);
            var t = Round2(g.Representative.ThicknessMm);
            var e1 = g.Edges[1];
            var e2 = g.Edges[2];
            var e3 = g.Edges[3];
            var e4 = g.Edges[4];
            var cutW = Round2(w - (e3 ?? 0) - (e4 ?? 0));
            var cutH = Round2(h - (e1 ?? 0) - (e2 ?? 0));

            totalAreaSqM += (w * h / 1_000_000.0) * g.Quantity;
            totalHoles += g.Holes.Count * g.Quantity;
            totalCutouts += g.Cutouts.Count * g.Quantity;

            AddEdgeLength(edgeMetersByThickness, e1, w * g.Quantity);
            AddEdgeLength(edgeMetersByThickness, e2, w * g.Quantity);
            AddEdgeLength(edgeMetersByThickness, e3, h * g.Quantity);
            AddEdgeLength(edgeMetersByThickness, e4, h * g.Quantity);

            var indexedHoles = g.Holes
                .Select((hole, idx) => new LayoutHoleSpec(
                    Index: idx + 1,
                    FaceNumber: hole.FaceNumber,
                    FaceCode: FaceCode(hole.FaceNumber),
                    UMm: hole.UMm,
                    VMm: hole.VMm,
                    DiameterMm: hole.DiameterMm,
                    DepthMm: hole.DepthMm,
                    Kind: hole.Kind))
                .ToArray();

            var baseWCode = FaceCode(g.BaseWFace);
            var baseHCode = FaceCode(g.BaseHFace);
            var baseTCode = FaceCode(g.BaseTFace);
            var baseSummary = $"{g.BaseWFace}·{baseWCode}, {g.BaseHFace}·{baseHCode}, {g.BaseTFace}·{baseTCode}";

            uniquePanels.Add(new LayoutUniquePanelSpec(
                Position: position,
                Code: code,
                Quantity: g.Quantity,
                PanelNames: g.PanelNames.ToArray(),
                ContainerNames: g.ContainerNames.ToArray(),
                PanelIds: g.PanelIds.ToArray(),
                WidthMm: w,
                HeightMm: h,
                ThicknessMm: t,
                CutWidthMm: cutW,
                CutHeightMm: cutH,
                Edge1Mm: e1,
                Edge2Mm: e2,
                Edge3Mm: e3,
                Edge4Mm: e4,
                EdgeSummary: FormatEdgeSummary(e1, e2, e3, e4),
                BaseWFace: g.BaseWFace,
                BaseWCode: baseWCode,
                BaseHFace: g.BaseHFace,
                BaseHCode: baseHCode,
                BaseTFace: g.BaseTFace,
                BaseTCode: baseTCode,
                BaseSummary: baseSummary,
                Lines: g.Lines,
                Holes: indexedHoles,
                Cutouts: g.Cutouts));
        }

        var edgeTotals = edgeMetersByThickness
            .Select(kvp => new LayoutEdgeTotalSpec(kvp.Key, Math.Round(kvp.Value / 1000.0, 2)))
            .ToArray();

        var resolvedName = string.IsNullOrWhiteSpace(drawingName)
            ? defaultTitle
            : drawingName.Trim();

        var summary = new LayoutSummarySpec(
            TotalPanelCount: flatPanels.Count,
            UniquePanelCount: uniquePanels.Count,
            TotalHoleCount: totalHoles,
            TotalCutoutCount: totalCutouts,
            TotalAreaSqM: Math.Round(totalAreaSqM, 2),
            EdgeTotals: edgeTotals);

        var cuttingPlan = CuttingPlanBuilder.Build(uniquePanels, cuttingOptions);

        return new LayoutDrawingSpec(
            ProjectId: project.Id,
            ProjectName: project.Name,
            DrawingName: resolvedName,
            PageFormat: DefaultPageFormat,
            GeneratedAtIso: DateTimeOffset.Now.ToString("dd.MM.yyyy HH:mm", RuCulture),
            Summary: summary,
            UniquePanels: uniquePanels,
            CuttingPlan: cuttingPlan);
    }

    private static void CollectPanels(
        PanelContainerResponse container,
        string? parentPath,
        List<PanelOccurrence> output)
    {
        var path = string.IsNullOrWhiteSpace(parentPath)
            ? container.Name
            : $"{parentPath} / {container.Name}";

        foreach (var panel in container.Panels)
        {
            output.Add(new PanelOccurrence(panel, path));
        }

        foreach (var child in container.Containers)
        {
            CollectPanels(child, path, output);
        }
    }

    private static Dictionary<int, double?> ExtractEdges(PanelResponse panel)
    {
        var map = new Dictionary<int, double?>
        {
            [1] = null,
            [2] = null,
            [3] = null,
            [4] = null
        };
        foreach (var face in panel.Faces)
        {
            if (face.Number is >= 1 and <= 4)
            {
                map[face.Number] = face.EdgeMm is { } value ? Round2(value) : null;
            }
        }
        return map;
    }

    /// <summary>
    /// Extracts holes in display/numbering order: grouped by drilling (flat faces 5/6 first,
    /// then edge faces 1..4, preserving each drilling's Position order) and keeping holes
    /// sequential within each drilling so numbers never interleave across drillings.
    /// </summary>
    private static List<CanonicalHole> ExtractOrderedHoles(IReadOnlyList<DrillingResponse> drillings)
    {
        var holes = new List<CanonicalHole>();
        var orderedDrillings = drillings
            .OrderBy(d => FaceSortRank(d.FaceNumber))
            .ThenBy(d => d.FaceNumber)
            .ThenBy(d => d.Position)
            .ThenBy(d => d.Id, StringComparer.Ordinal);

        foreach (var drilling in orderedDrillings)
        {
            foreach (var hole in drilling.Holes)
            {
                holes.Add(new CanonicalHole(
                    FaceNumber: drilling.FaceNumber,
                    UMm: Round2(hole.UMm),
                    VMm: Round2(hole.VMm),
                    DiameterMm: Round2(hole.DiameterMm),
                    DepthMm: Round2(hole.DepthMm),
                    Kind: string.IsNullOrWhiteSpace(hole.Kind) ? "custom" : hole.Kind.Trim().ToLowerInvariant()));
            }
        }
        return holes;
    }

    private static List<CanonicalHole> ExtractCanonicalHoles(IReadOnlyList<DrillingResponse> drillings)
    {
        var holes = new List<CanonicalHole>();
        foreach (var drilling in drillings)
        {
            foreach (var hole in drilling.Holes)
            {
                holes.Add(new CanonicalHole(
                    FaceNumber: drilling.FaceNumber,
                    UMm: Round2(hole.UMm),
                    VMm: Round2(hole.VMm),
                    DiameterMm: Round2(hole.DiameterMm),
                    DepthMm: Round2(hole.DepthMm),
                    Kind: string.IsNullOrWhiteSpace(hole.Kind) ? "custom" : hole.Kind.Trim().ToLowerInvariant()));
            }
        }

        holes.Sort((a, b) =>
        {
            var cmp = a.FaceNumber.CompareTo(b.FaceNumber);
            if (cmp != 0) return cmp;
            cmp = a.UMm.CompareTo(b.UMm);
            if (cmp != 0) return cmp;
            cmp = a.VMm.CompareTo(b.VMm);
            if (cmp != 0) return cmp;
            cmp = a.DiameterMm.CompareTo(b.DiameterMm);
            if (cmp != 0) return cmp;
            cmp = a.DepthMm.CompareTo(b.DepthMm);
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a.Kind, b.Kind);
        });
        return holes;
    }

    private static IReadOnlyList<LayoutDrillingLineSpec> ExtractCanonicalLines(IReadOnlyList<DrillingResponse> drillings)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<LayoutDrillingLineSpec>();
        foreach (var drilling in drillings)
        {
            var line = new LayoutDrillingLineSpec(
                FaceNumber: drilling.FaceNumber,
                StartUMm: Round2(drilling.Line.StartUMm),
                StartVMm: Round2(drilling.Line.StartVMm),
                EndUMm: Round2(drilling.Line.EndUMm),
                EndVMm: Round2(drilling.Line.EndVMm));
            var key = FormattableString.Invariant(
                $"{line.FaceNumber}:{line.StartUMm:0.##},{line.StartVMm:0.##}->{line.EndUMm:0.##},{line.EndVMm:0.##}");
            if (seen.Add(key))
            {
                result.Add(line);
            }
        }
        return result;
    }

    private static IReadOnlyList<LayoutCutoutShapeSpec> ExtractOrderedCutouts(IReadOnlyList<CutoutResponse> cutouts)
    {
        var result = new List<LayoutCutoutShapeSpec>();
        var orderedCutouts = cutouts
            .OrderBy(c => FaceSortRank(c.FaceNumber))
            .ThenBy(c => c.FaceNumber)
            .ThenBy(c => c.Position)
            .ThenBy(c => c.Id, StringComparer.Ordinal);

        var nextIndex = 1;
        foreach (var cutout in orderedCutouts)
        {
            var faceCode = FaceCode(cutout.FaceNumber);
            var refEdgeCode = FaceCode(cutout.ReferenceEdge);
            foreach (var s in cutout.Shapes)
            {
                result.Add(new LayoutCutoutShapeSpec(
                    Index: nextIndex++,
                    FaceNumber: cutout.FaceNumber,
                    FaceCode: faceCode,
                    ReferenceEdge: cutout.ReferenceEdge,
                    ReferenceEdgeCode: refEdgeCode,
                    Kind: s.Kind,
                    Corner: s.Corner,
                    UMm: s.UMm is { } u ? Round2(u) : null,
                    VMm: s.VMm is { } v ? Round2(v) : null,
                    WidthUMm: s.WidthUMm is { } wu ? Round2(wu) : null,
                    HeightVMm: s.HeightVMm is { } hv ? Round2(hv) : null,
                    RadiusMm: s.RadiusMm is { } r ? Round2(r) : null,
                    CornerRadiusMm: s.CornerRadiusMm is { } cr ? Round2(cr) : null));
            }
        }
        return result;
    }

    private static string BuildSignature(
        PanelResponse panel,
        Dictionary<int, double?> edges,
        int baseW,
        int baseH,
        int baseT,
        List<CanonicalHole> holes,
        IReadOnlyList<LayoutCutoutShapeSpec> cutouts)
    {
        var sb = new StringBuilder();
        sb.Append(FormattableString.Invariant(
            $"{Round2(panel.WidthMm):0.##}x{Round2(panel.HeightMm):0.##}x{Round2(panel.ThicknessMm):0.##}|"));
        for (var f = 1; f <= 4; f++)
        {
            if (f > 1) sb.Append(',');
            sb.Append(edges[f] is { } v ? FormattableString.Invariant($"{v:0.##}") : "-");
        }
        sb.Append(FormattableString.Invariant($"|b:{baseW},{baseH},{baseT}|"));
        foreach (var h in holes)
        {
            sb.Append(FormattableString.Invariant(
                $"{h.FaceNumber}:{h.UMm:0.##},{h.VMm:0.##},{h.DiameterMm:0.##},{h.DepthMm:0.##},{h.Kind};"));
        }
        if (cutouts.Count > 0)
        {
            sb.Append("|c:");
            var sortedCutouts = cutouts
                .Select(c => FormattableString.Invariant(
                    $"{c.FaceNumber}:{c.ReferenceEdge}:{c.Kind}:{c.Corner}:{c.UMm:0.##},{c.VMm:0.##},{c.WidthUMm:0.##},{c.HeightVMm:0.##},{c.RadiusMm:0.##},{c.CornerRadiusMm:0.##}"))
                .OrderBy(s => s, StringComparer.Ordinal);
            foreach (var key in sortedCutouts)
            {
                sb.Append(key).Append(';');
            }
        }
        return sb.ToString();
    }

    private static void AddEdgeLength(SortedDictionary<double, double> totals, double? thicknessMm, double lengthMm)
    {
        if (thicknessMm is not { } t || t <= 0 || lengthMm <= 0) return;
        totals[t] = totals.GetValueOrDefault(t) + lengthMm;
    }

    private static string FormatEdgeSummary(double? e1, double? e2, double? e3, double? e4)
    {
        var parts = new List<string>(4);
        if (e1 is { } v1) parts.Add($"Ш1:{FormatNum(v1)}");
        if (e2 is { } v2) parts.Add($"Ш2:{FormatNum(v2)}");
        if (e3 is { } v3) parts.Add($"В1:{FormatNum(v3)}");
        if (e4 is { } v4) parts.Add($"В2:{FormatNum(v4)}");
        return parts.Count == 0 ? "—" : string.Join(" ", parts);
    }

    private static string FormatNum(double value) =>
        value.ToString("0.##", RuCulture);

    private static int FaceSortRank(int faceNumber) => faceNumber is 5 or 6 ? 0 : 1;

    private static string FaceCode(int faceNumber) => faceNumber switch
    {
        1 => "Ш1",
        2 => "Ш2",
        3 => "В1",
        4 => "В2",
        5 => "Верх",
        6 => "Низ",
        _ => faceNumber.ToString(CultureInfo.InvariantCulture)
    };

    private static double Round2(double value) => Math.Round(value, 2);

    private sealed record PanelOccurrence(PanelResponse Panel, string ContainerPath);

    private sealed record CanonicalHole(
        int FaceNumber,
        double UMm,
        double VMm,
        double DiameterMm,
        double DepthMm,
        string Kind);

    private sealed class PanelGroupBuilder(
        PanelResponse representative,
        Dictionary<int, double?> edges,
        int baseWFace,
        int baseHFace,
        int baseTFace,
        List<CanonicalHole> holes,
        IReadOnlyList<LayoutDrillingLineSpec> lines,
        IReadOnlyList<LayoutCutoutShapeSpec> cutouts)
    {
        public PanelResponse Representative { get; } = representative;
        public Dictionary<int, double?> Edges { get; } = edges;
        public int BaseWFace { get; } = baseWFace;
        public int BaseHFace { get; } = baseHFace;
        public int BaseTFace { get; } = baseTFace;
        public List<CanonicalHole> Holes { get; } = holes;
        public IReadOnlyList<LayoutDrillingLineSpec> Lines { get; } = lines;
        public IReadOnlyList<LayoutCutoutShapeSpec> Cutouts { get; } = cutouts;
        public List<string> PanelIds { get; } = [];
        public List<string> PanelNames { get; } = [];
        public List<string> ContainerNames { get; } = [];
        public int Quantity => PanelIds.Count;

        public void AddOccurrence(string panelId, string panelName, string containerPath)
        {
            PanelIds.Add(panelId);
            var trimmedName = panelName?.Trim();
            if (!string.IsNullOrEmpty(trimmedName) &&
                !PanelNames.Contains(trimmedName, StringComparer.Ordinal))
            {
                PanelNames.Add(trimmedName);
            }
            if (!ContainerNames.Contains(containerPath, StringComparer.Ordinal))
            {
                ContainerNames.Add(containerPath);
            }
        }
    }
}

public sealed record LayoutDrawingSpec(
    [property: JsonPropertyName("project_id")] string ProjectId,
    [property: JsonPropertyName("project_name")] string ProjectName,
    [property: JsonPropertyName("drawing_name")] string DrawingName,
    [property: JsonPropertyName("page_format")] string PageFormat,
    [property: JsonPropertyName("generated_at")] string GeneratedAtIso,
    [property: JsonPropertyName("summary")] LayoutSummarySpec Summary,
    [property: JsonPropertyName("unique_panels")] IReadOnlyList<LayoutUniquePanelSpec> UniquePanels,
    [property: JsonPropertyName("cutting_plan")] LayoutCuttingPlanSpec CuttingPlan);

public sealed record LayoutSummarySpec(
    [property: JsonPropertyName("total_panel_count")] int TotalPanelCount,
    [property: JsonPropertyName("unique_panel_count")] int UniquePanelCount,
    [property: JsonPropertyName("total_hole_count")] int TotalHoleCount,
    [property: JsonPropertyName("total_cutout_count")] int TotalCutoutCount,
    [property: JsonPropertyName("total_area_sqm")] double TotalAreaSqM,
    [property: JsonPropertyName("edge_totals")] IReadOnlyList<LayoutEdgeTotalSpec> EdgeTotals);

public sealed record LayoutEdgeTotalSpec(
    [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
    [property: JsonPropertyName("total_meters")] double TotalMeters);

public sealed record LayoutUniquePanelSpec(
    [property: JsonPropertyName("position")] int Position,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("panel_names")] IReadOnlyList<string> PanelNames,
    [property: JsonPropertyName("container_names")] IReadOnlyList<string> ContainerNames,
    [property: JsonPropertyName("panel_ids")] IReadOnlyList<string> PanelIds,
    [property: JsonPropertyName("width_mm")] double WidthMm,
    [property: JsonPropertyName("height_mm")] double HeightMm,
    [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
    [property: JsonPropertyName("cut_width_mm")] double CutWidthMm,
    [property: JsonPropertyName("cut_height_mm")] double CutHeightMm,
    [property: JsonPropertyName("edge1_mm")] double? Edge1Mm,
    [property: JsonPropertyName("edge2_mm")] double? Edge2Mm,
    [property: JsonPropertyName("edge3_mm")] double? Edge3Mm,
    [property: JsonPropertyName("edge4_mm")] double? Edge4Mm,
    [property: JsonPropertyName("edge_summary")] string EdgeSummary,
    [property: JsonPropertyName("base_w_face")] int BaseWFace,
    [property: JsonPropertyName("base_w_code")] string BaseWCode,
    [property: JsonPropertyName("base_h_face")] int BaseHFace,
    [property: JsonPropertyName("base_h_code")] string BaseHCode,
    [property: JsonPropertyName("base_t_face")] int BaseTFace,
    [property: JsonPropertyName("base_t_code")] string BaseTCode,
    [property: JsonPropertyName("base_summary")] string BaseSummary,
    [property: JsonPropertyName("lines")] IReadOnlyList<LayoutDrillingLineSpec> Lines,
    [property: JsonPropertyName("holes")] IReadOnlyList<LayoutHoleSpec> Holes,
    [property: JsonPropertyName("cutouts")] IReadOnlyList<LayoutCutoutShapeSpec> Cutouts);

public sealed record LayoutCutoutShapeSpec(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("face_number")] int FaceNumber,
    [property: JsonPropertyName("face_code")] string FaceCode,
    [property: JsonPropertyName("reference_edge")] int ReferenceEdge,
    [property: JsonPropertyName("reference_edge_code")] string ReferenceEdgeCode,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("corner")] string? Corner,
    [property: JsonPropertyName("u_mm")] double? UMm,
    [property: JsonPropertyName("v_mm")] double? VMm,
    [property: JsonPropertyName("width_u_mm")] double? WidthUMm,
    [property: JsonPropertyName("height_v_mm")] double? HeightVMm,
    [property: JsonPropertyName("radius_mm")] double? RadiusMm,
    [property: JsonPropertyName("corner_radius_mm")] double? CornerRadiusMm);

public sealed record LayoutDrillingLineSpec(
    [property: JsonPropertyName("face_number")] int FaceNumber,
    [property: JsonPropertyName("start_u_mm")] double StartUMm,
    [property: JsonPropertyName("start_v_mm")] double StartVMm,
    [property: JsonPropertyName("end_u_mm")] double EndUMm,
    [property: JsonPropertyName("end_v_mm")] double EndVMm);

public sealed record LayoutHoleSpec(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("face_number")] int FaceNumber,
    [property: JsonPropertyName("face_code")] string FaceCode,
    [property: JsonPropertyName("u_mm")] double UMm,
    [property: JsonPropertyName("v_mm")] double VMm,
    [property: JsonPropertyName("diameter_mm")] double DiameterMm,
    [property: JsonPropertyName("depth_mm")] double DepthMm,
    [property: JsonPropertyName("kind")] string Kind);
