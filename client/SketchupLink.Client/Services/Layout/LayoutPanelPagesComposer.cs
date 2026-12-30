namespace SketchupLink.Client.Services.Layout;

/// <summary>
/// Composes the individual deduplicated panel technical drawing pages:
/// orthographic flat-face map (faces 5 &amp; 6), 4 unfolded edge strips (Ш1, Ш2, В1, В2),
/// edge banding indicators, through-cutouts, hole circles with anti-collision callouts,
/// coordinate ticks, info card, and paginated hole coordinate tables.
/// </summary>
internal sealed class LayoutPanelPagesComposer
{
    private const int HolesRowsFirstPage = 25;
    private const int HolesRowsContPage = 32;
    private const double PanelInfoCardWMm = 92.0;
    private const double PanelInfoCardMinHMm = 36.5;
    private const double PanelInfoFontSize = 6.6;
    private const double PanelRightColMaxHMm = 172.0;
    private const double PanelCardHolesGapMm = 3.0;

    private static readonly double[] NiceScales =
        [1.0, 1.5, 2.0, 2.5, 3.0, 4.0, 5.0, 6.0, 8.0, 10.0, 12.0, 15.0, 20.0, 25.0, 30.0, 40.0, 50.0];

    private static readonly Dictionary<string, string> HoleKindLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["rastex_cam"] = "Rastex чаш.",
        ["rastex_edge"] = "Rastex ввод",
        ["rastex_bolt"] = "Rastex шток",
        ["rastex"] = "Rastex 15",
        ["dowel"] = "Шкант",
        ["system32"] = "Мастер 32",
        ["custom"] = "Отверстие"
    };

    private readonly LayoutDrawingSpec _spec;

    public LayoutPanelPagesComposer(LayoutDrawingSpec spec)
    {
        _spec = spec;
    }

    public int TotalPageCount =>
        _spec.UniquePanels.Sum(panel =>
        {
            var holeCount = panel.Holes.Count;
            var firstCap = HolesFirstPageFor(panel);
            return holeCount <= firstCap
                ? 1
                : 1 + (int)Math.Ceiling((holeCount - firstCap) / (double)HolesRowsContPage);
        });

    public int BuildPages(List<LayoutRenderPage> pages, int startPageNum, int totalPages)
    {
        var pageNum = startPageNum;

        foreach (var panel in _spec.UniquePanels)
        {
            var canvas = new LayoutPageCanvas(
                $"{panel.Code} ({LayoutStyle.FormatNum(panel.WidthMm)}x{LayoutStyle.FormatNum(panel.HeightMm)}) ×{panel.Quantity}");
            var headerTitle =
                $"{panel.Code}  ·  {LayoutStyle.FormatNum(panel.WidthMm)} × {LayoutStyle.FormatNum(panel.HeightMm)} × {LayoutStyle.FormatNum(panel.ThicknessMm)} мм  (распил {LayoutStyle.FormatNum(panel.CutWidthMm)} × {LayoutStyle.FormatNum(panel.CutHeightMm)} мм)";

            canvas.DrawPageFrame(headerTitle, _spec.GeneratedAtIso, pageNum, totalPages, $"Кол-во: {panel.Quantity} шт.");

            var scaleDenom = DrawOrthographicMap(canvas, panel, 13.0, 25.0, 175.0, 172.0);

            var firstCap = HolesFirstPageFor(panel);
            var firstHoles = panel.Holes.Take(firstCap).ToArray();
            var cardH = DrawPanelInfoCard(canvas, panel, scaleDenom, 192.0, 25.0, PanelInfoCardWMm);
            var holesY = 25.0 + cardH + PanelCardHolesGapMm;
            var holesMaxH = Math.Max(25.0 + PanelRightColMaxHMm - holesY, 20.0);

            DrawHolesTable(canvas, firstHoles, 192.0, holesY, PanelInfoCardWMm, holesMaxH,
                emptyMessage: "Присадка отсутствует (0 отверстий)",
                truncatedNote: panel.Holes.Count > firstCap);

            pages.Add(canvas.Build());
            pageNum++;

            if (panel.Holes.Count > firstCap)
            {
                var remaining = panel.Holes.Skip(firstCap).ToArray();
                var contIdx = 0;
                for (var offset = 0; offset < remaining.Length; offset += HolesRowsContPage)
                {
                    var chunk = remaining.Skip(offset).Take(HolesRowsContPage).ToArray();
                    var contCanvas = new LayoutPageCanvas($"{panel.Code} отв. ({contIdx + 2})");
                    contCanvas.DrawPageFrame(
                        $"{panel.Code} — Таблица отверстий (продолжение {contIdx + 2})",
                        _spec.GeneratedAtIso, pageNum, totalPages, $"Кол-во: {panel.Quantity} шт.");
                    DrawHolesTable(contCanvas, chunk, 13.0, 25.0, 271.0, 172.0,
                        emptyMessage: string.Empty, truncatedNote: false);
                    pages.Add(contCanvas.Build());
                    pageNum++;
                    contIdx++;
                }
            }
        }

        return pageNum;
    }

    private static double DrawOrthographicMap(
        LayoutPageCanvas canvas,
        LayoutUniquePanelSpec panel,
        double zx,
        double zy,
        double zw,
        double zh)
    {
        var wMm = panel.WidthMm;
        var hMm = panel.HeightMm;
        var tMm = panel.ThicknessMm;
        var baseW = panel.BaseWFace;
        var baseH = panel.BaseHFace;
        var baseT = panel.BaseTFace;

        canvas.AddRect(LayoutStyle.LayerDrawing, zx, zy, zw, zh, LayoutStyle.ColorGrid, 0.4, LayoutStyle.ColorWhite);

        const double stripT = 9.0;
        const double stripGap = 4.5;
        const double dimPad = 13.5;
        const double totalPad = stripT + stripGap + dimPad;

        var availW = zw - 2.0 * totalPad;
        var availH = zh - 2.0 * totalPad;
        var rawScale = Math.Min(availW / Math.Max(wMm, 1.0), availH / Math.Max(hMm, 1.0));
        var rawDenom = 1.0 / Math.Max(rawScale, 0.001);
        var scaleDenom = NiceScales.FirstOrDefault(s => s >= rawDenom);
        if (scaleDenom <= 0) scaleDenom = Math.Ceiling(rawDenom);
        var scale = 1.0 / scaleDenom;

        var pw = wMm * scale;
        var ph = hMm * scale;
        var px = zx + (zw - pw) / 2.0;
        var py = zy + (zh - ph) / 2.0;

        // 1. Main flat face background
        canvas.AddRect(LayoutStyle.LayerDrawing, px, py, pw, ph, LayoutStyle.ColorInk, 1.0, LayoutStyle.ColorPanelBg);

        // 2. Edge banding highlight strokes along the perimeter
        canvas.DrawEdgeBandStroke(LayoutStyle.LayerDrawing, panel.Edge1Mm, px, py + ph, px + pw, py + ph); // Ш1 bottom
        canvas.DrawEdgeBandStroke(LayoutStyle.LayerDrawing, panel.Edge2Mm, px, py, px + pw, py);           // Ш2 top
        canvas.DrawEdgeBandStroke(LayoutStyle.LayerDrawing, panel.Edge3Mm, px, py, px, py + ph);           // В1 left
        canvas.DrawEdgeBandStroke(LayoutStyle.LayerDrawing, panel.Edge4Mm, px + pw, py, px + pw, py + ph); // В2 right

        double XPaper(double uMm) => baseW == 4 ? px + (wMm - uMm) * scale : px + uMm * scale;
        double YPaper(double vMm) => baseH == 2 ? py + vMm * scale : py + (hMm - vMm) * scale;

        // 3. Coordinate origin marker (0,0) at active base corner
        var originX = baseW == 4 ? px + pw : px;
        var originY = baseH == 2 ? py : py + ph;
        var uDir = baseW == 4 ? -1.0 : 1.0;
        var vDir = baseH == 2 ? 1.0 : -1.0;
        var axisLen = Math.Max(Math.Min(11.0, Math.Min(pw * 0.25, ph * 0.25)), 5.0);

        canvas.AddLine(LayoutStyle.LayerAnnot, originX, originY, originX + uDir * axisLen, originY, LayoutStyle.ColorAxis, 0.9);
        canvas.AddLine(LayoutStyle.LayerAnnot, originX, originY, originX, originY + vDir * axisLen, LayoutStyle.ColorAxis, 0.9);
        canvas.AddCircle(LayoutStyle.LayerAnnot, originX, originY, 0.9, LayoutStyle.ColorAxis, 0.6, LayoutStyle.ColorAxis);

        var uLblAnchor = uDir > 0 ? LayoutStyle.AnchorCenterLeft : LayoutStyle.AnchorCenterRight;
        var vLblAnchor = vDir < 0 ? LayoutStyle.AnchorBottomLeft : LayoutStyle.AnchorTopLeft;
        canvas.AddText(LayoutStyle.LayerAnnot, "U", originX + uDir * (axisLen + 1.5), originY + (vDir < 0 ? -1.5 : 1.5),
            uLblAnchor, size: 6.5, bold: true, color: LayoutStyle.ColorAxis);
        canvas.AddText(LayoutStyle.LayerAnnot, "V", originX + (uDir > 0 ? 1.8 : -4.2), originY + vDir * (axisLen + 1.0),
            vLblAnchor, size: 6.5, bold: true, color: LayoutStyle.ColorAxis);

        // 3.5. Flat-face through-cutouts
        var flatCutouts = panel.Cutouts.Where(c => c.FaceNumber is 5 or 6).ToArray();
        if (flatCutouts.Length > 0)
        {
            DrawFlatCutouts(canvas, flatCutouts, wMm, hMm, scale, XPaper, YPaper);
        }

        // 4. Flat-face drilling lines & holes
        var flatHoles = panel.Holes.Where(h => h.FaceNumber is 5 or 6).ToArray();
        var hasFace5 = flatHoles.Any(h => h.FaceNumber == 5);
        var hasFace6 = flatHoles.Any(h => h.FaceNumber == 6);
        var bothFlat = hasFace5 && hasFace6;

        var faceBanner = bothFlat
            ? "Пласти: 5 (Верх, сплош.) и 6 (Низ, пунктир)"
            : hasFace5
                ? "Пласть: Грань 5 — Верх (+Z)"
                : hasFace6
                    ? "Пласть: Грань 6 — Низ (-Z)"
                    : "Пласть: без присадки";
        canvas.AddText(LayoutStyle.LayerAnnot, faceBanner, zx + 3.0, zy + 3.5,
            LayoutStyle.AnchorCenterLeft, size: 7.0, bold: true, color: LayoutStyle.ColorMuted);
        DrawDrillDiameterLegend(canvas, panel.Holes, scale, zx, zy, zw);

        foreach (var l in panel.Lines.Where(l => l.FaceNumber is 5 or 6))
        {
            canvas.AddLine(LayoutStyle.LayerDrilling,
                XPaper(l.StartUMm), YPaper(l.StartVMm),
                XPaper(l.EndUMm), YPaper(l.EndVMm),
                LayoutStyle.ColorGuide, 0.45, LayoutStyle.PatternDash);
        }

        var placedLabels = new List<CalloutBox>();
        var flatHoleGeoms = flatHoles.Select(h =>
        {
            var cx = XPaper(h.UMm);
            var cy = YPaper(h.VMm);
            var rPaper = HolePaperRadius(h.DiameterMm, scale);
            return new HoleGeom(h, cx, cy, h.DiameterMm, rPaper);
        }).ToArray();
        var panelBounds = new RectBounds(px, py, px + pw, py + ph);

        foreach (var g in flatHoleGeoms)
        {
            var isF5 = g.Hole.FaceNumber == 5;
            var stroke = isF5 ? LayoutStyle.ColorFace5Stroke : LayoutStyle.ColorFace6Stroke;
            var fill = isF5 ? LayoutStyle.ColorFace5Fill : LayoutStyle.ColorFace6Fill;
            var pattern = !isF5 && bothFlat ? LayoutStyle.PatternDash : LayoutStyle.PatternSolid;

            canvas.AddCircle(LayoutStyle.LayerDrilling, g.Cx, g.Cy, g.R, stroke, HoleStrokeWidth(g.Dia), fill, pattern);
            if (g.Dia >= 14.0)
            {
                canvas.AddCircle(LayoutStyle.LayerDrilling, g.Cx, g.Cy, g.R * 0.55, stroke, 0.45, null);
            }
            var crossArm = g.R + Math.Min(0.45 + g.R * 0.08, 0.75);
            canvas.DrawCrosshair(LayoutStyle.LayerDrilling, g.Cx, g.Cy, crossArm, stroke);
            DrawHoleCallout(canvas, g.Hole.Index.ToString(), g.Cx, g.Cy, g.R, stroke, placedLabels,
                flatHoleGeoms, panelBounds, preferBelow: false);
        }

        // 5. Four unfolded edge strips (Ш1, Ш2, В1, В2)
        DrawHorizontalEdgeStrip(canvas,
            code: baseH == 1 ? "1: Ш1 [база]" : "1: Ш1", edgeMm: panel.Edge1Mm,
            sx: px, sy: py + ph + stripGap, sw: pw, sh: stripT,
            spanMm: wMm, tMm: tMm, scale: scale, baseW: baseW, baseT: baseT,
            flipV: true, bandOnBottom: true,
            holes: panel.Holes.Where(h => h.FaceNumber == 1).ToArray());

        DrawHorizontalEdgeStrip(canvas,
            code: baseH == 2 ? "2: Ш2 [база]" : "2: Ш2", edgeMm: panel.Edge2Mm,
            sx: px, sy: py - stripGap - stripT, sw: pw, sh: stripT,
            spanMm: wMm, tMm: tMm, scale: scale, baseW: baseW, baseT: baseT,
            flipV: false, bandOnBottom: false,
            holes: panel.Holes.Where(h => h.FaceNumber == 2).ToArray());

        DrawVerticalEdgeStrip(canvas,
            code: baseW == 3 ? "3: В1 [база]" : "3: В1", edgeMm: panel.Edge3Mm,
            sx: px - stripGap - stripT, sy: py, sw: stripT, sh: ph,
            spanMm: hMm, tMm: tMm, scale: scale, baseH: baseH, baseT: baseT,
            flipV: false, bandOnLeft: true,
            holes: panel.Holes.Where(h => h.FaceNumber == 3).ToArray());

        DrawVerticalEdgeStrip(canvas,
            code: baseW == 4 ? "4: В2 [база]" : "4: В2", edgeMm: panel.Edge4Mm,
            sx: px + pw + stripGap, sy: py, sw: stripT, sh: ph,
            spanMm: hMm, tMm: tMm, scale: scale, baseH: baseH, baseT: baseT,
            flipV: true, bandOnLeft: false,
            holes: panel.Holes.Where(h => h.FaceNumber == 4).ToArray());

        // 6. Overall dimensions
        var dimY = py + ph + stripGap + stripT + 6.5;
        canvas.DrawHorizontalDimension(LayoutStyle.LayerAnnot, px, px + pw, dimY,
            py + ph + stripGap + stripT + 1.0, $"{LayoutStyle.FormatNum(wMm)} мм");

        var dimX = px - stripGap - stripT - 6.5;
        canvas.DrawVerticalDimension(LayoutStyle.LayerAnnot, py, py + ph, dimX,
            px - stripGap - stripT - 1.0, $"{LayoutStyle.FormatNum(hMm)} мм");

        // 7. Coordinate ticks
        DrawCoordinateTicks(canvas, px, py, pw, ph, wMm, hMm, scale, baseW, baseH, panel.Holes);

        return scaleDenom;
    }

    private static void DrawFlatCutouts(
        LayoutPageCanvas canvas,
        LayoutCutoutShapeSpec[] cutouts,
        double wMm,
        double hMm,
        double scale,
        Func<double, double> xPaper,
        Func<double, double> yPaper)
    {
        foreach (var c in cutouts)
        {
            switch (c.Kind)
            {
                case "fillet":
                {
                    var r = c.RadiusMm ?? 0;
                    if (r <= 0.1) continue;
                    const int segs = 12;
                    var arcPts = new (double U, double V)[segs + 1];
                    var valid = true;
                    for (var i = 0; i <= segs; i++)
                    {
                        double a, cx, cy;
                        switch (c.Corner)
                        {
                            case "u0_v0":
                                a = 1.5 * Math.PI - 0.5 * Math.PI * i / segs;
                                cx = r; cy = r;
                                break;
                            case "u1_v0":
                                a = -0.5 * Math.PI * i / segs;
                                cx = wMm - r; cy = r;
                                break;
                            case "u1_v1":
                                a = 0.5 * Math.PI - 0.5 * Math.PI * i / segs;
                                cx = wMm - r; cy = hMm - r;
                                break;
                            case "u0_v1":
                                a = Math.PI - 0.5 * Math.PI * i / segs;
                                cx = r; cy = hMm - r;
                                break;
                            default:
                                valid = false;
                                a = 0; cx = 0; cy = 0;
                                break;
                        }
                        if (!valid) break;
                        arcPts[i] = (cx + r * Math.Cos(a), cy + r * Math.Sin(a));
                    }
                    if (!valid) continue;
                    for (var i = 0; i < segs; i++)
                    {
                        canvas.AddLine(LayoutStyle.LayerDrilling,
                            xPaper(arcPts[i].U), yPaper(arcPts[i].V),
                            xPaper(arcPts[i + 1].U), yPaper(arcPts[i + 1].V),
                            LayoutStyle.ColorCutoutStroke, 0.9);
                    }
                    break;
                }
                case "rect":
                {
                    var u0 = c.UMm ?? 0;
                    var v0 = c.VMm ?? 0;
                    var wu = c.WidthUMm ?? 0;
                    var hv = c.HeightVMm ?? 0;
                    if (wu <= 0.1 || hv <= 0.1) continue;
                    var x1 = xPaper(u0);
                    var x2 = xPaper(u0 + wu);
                    var y1 = yPaper(v0);
                    var y2 = yPaper(v0 + hv);
                    canvas.AddRect(LayoutStyle.LayerDrilling,
                        Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1),
                        LayoutStyle.ColorCutoutStroke, 0.9, LayoutStyle.ColorCutoutFill);
                    break;
                }
                case "circle":
                {
                    var cu = c.UMm ?? 0;
                    var cv = c.VMm ?? 0;
                    var r = c.RadiusMm ?? 0;
                    if (r <= 0.1) continue;
                    canvas.AddCircle(LayoutStyle.LayerDrilling, xPaper(cu), yPaper(cv), r * scale,
                        LayoutStyle.ColorCutoutStroke, 0.9, LayoutStyle.ColorCutoutFill);
                    break;
                }
            }
        }
    }

    private static void DrawHorizontalEdgeStrip(
        LayoutPageCanvas canvas,
        string code,
        double? edgeMm,
        double sx,
        double sy,
        double sw,
        double sh,
        double spanMm,
        double tMm,
        double scale,
        int baseW,
        int baseT,
        bool flipV,
        bool bandOnBottom,
        LayoutHoleSpec[] holes)
    {
        var bg = holes.Length == 0 ? LayoutStyle.ColorWhite : LayoutStyle.ColorStripDrilledBg;
        canvas.AddRect(LayoutStyle.LayerDrawing, sx, sy, sw, sh, LayoutStyle.ColorBorder, 0.6, bg);
        canvas.AddLine(LayoutStyle.LayerDrilling, sx, sy + sh / 2.0, sx + sw, sy + sh / 2.0,
            LayoutStyle.ColorGrid, 0.35, LayoutStyle.PatternDash);

        if (edgeMm is { } ev && ev > 0)
        {
            var c = LayoutStyle.EdgeColor(ev);
            var barY = bandOnBottom ? sy + sh - 1.6 : sy;
            canvas.AddRect(LayoutStyle.LayerDrawing, sx, barY, sw, 1.6, c, 0.3, c);
        }

        var label = edgeMm is { } e && e > 0 ? $"{code} · кр. {LayoutStyle.FormatNum(e)}" : code;
        var lblY = bandOnBottom ? sy + sh - 2.6 : sy + 2.6;
        canvas.AddText(LayoutStyle.LayerAnnot, label, sx + sw / 2.0, lblY,
            LayoutStyle.AnchorCenterCenter, size: 6.0,
            bold: holes.Length > 0 || code.Contains("[база]", StringComparison.Ordinal),
            color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);

        var placed = new List<CalloutBox>();
        var geoms = holes.Select(h =>
        {
            var uPhys = baseW == 4 ? spanMm - h.UMm : h.UMm;
            var cx = sx + uPhys * scale;
            var vPhys = baseT == 5 ? tMm - h.VMm : h.VMm;
            var vFrac = tMm > 0 ? vPhys / tMm : 0.5;
            var cy = flipV ? sy + sh * (1.0 - vFrac) : sy + sh * vFrac;
            var rPaper = HolePaperRadius(h.DiameterMm, scale, sh * 0.34);
            return new HoleGeom(h, cx, cy, h.DiameterMm, rPaper);
        }).ToArray();

        foreach (var g in geoms)
        {
            canvas.AddCircle(LayoutStyle.LayerDrilling, g.Cx, g.Cy, g.R,
                LayoutStyle.ColorEdgeHoleStroke, HoleStrokeWidth(g.Dia), LayoutStyle.ColorEdgeHoleFill);
            if (g.Dia >= 14.0)
            {
                canvas.AddCircle(LayoutStyle.LayerDrilling, g.Cx, g.Cy, g.R * 0.55,
                    LayoutStyle.ColorEdgeHoleStroke, 0.45, null);
            }
            var crossArm = g.R + Math.Min(0.40 + g.R * 0.08, 0.65);
            canvas.DrawCrosshair(LayoutStyle.LayerDrilling, g.Cx, g.Cy, crossArm, LayoutStyle.ColorEdgeHoleStroke);
            DrawHoleCallout(canvas, g.Hole.Index.ToString(), g.Cx, g.Cy, g.R,
                LayoutStyle.ColorEdgeHoleStroke, placed, geoms, bounds: null, preferBelow: !bandOnBottom);
        }
    }

    private static void DrawVerticalEdgeStrip(
        LayoutPageCanvas canvas,
        string code,
        double? edgeMm,
        double sx,
        double sy,
        double sw,
        double sh,
        double spanMm,
        double tMm,
        double scale,
        int baseH,
        int baseT,
        bool flipV,
        bool bandOnLeft,
        LayoutHoleSpec[] holes)
    {
        var bg = holes.Length == 0 ? LayoutStyle.ColorWhite : LayoutStyle.ColorStripDrilledBg;
        canvas.AddRect(LayoutStyle.LayerDrawing, sx, sy, sw, sh, LayoutStyle.ColorBorder, 0.6, bg);
        canvas.AddLine(LayoutStyle.LayerDrilling, sx + sw / 2.0, sy, sx + sw / 2.0, sy + sh,
            LayoutStyle.ColorGrid, 0.35, LayoutStyle.PatternDash);

        if (edgeMm is { } ev && ev > 0)
        {
            var c = LayoutStyle.EdgeColor(ev);
            var barX = bandOnLeft ? sx : sx + sw - 1.6;
            canvas.AddRect(LayoutStyle.LayerDrawing, barX, sy, 1.6, sh, c, 0.3, c);
        }

        var label = edgeMm is { } e && e > 0 ? $"{code}\n({LayoutStyle.FormatNum(e)})" : code;
        canvas.AddText(LayoutStyle.LayerAnnot, label, sx + sw / 2.0, sy + sh / 2.0,
            LayoutStyle.AnchorCenterCenter, size: 5.8,
            bold: holes.Length > 0 || code.Contains("[база]", StringComparison.Ordinal),
            color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);

        var placed = new List<CalloutBox>();
        var geoms = holes.Select(h =>
        {
            var yPhys = baseH == 2 ? spanMm - h.UMm : h.UMm;
            var cy = sy + (spanMm - yPhys) * scale;
            var vPhys = baseT == 5 ? tMm - h.VMm : h.VMm;
            var vFrac = tMm > 0 ? vPhys / tMm : 0.5;
            var cx = flipV ? sx + sw * (1.0 - vFrac) : sx + sw * vFrac;
            var rPaper = HolePaperRadius(h.DiameterMm, scale, sw * 0.34);
            return new HoleGeom(h, cx, cy, h.DiameterMm, rPaper);
        }).ToArray();

        foreach (var g in geoms)
        {
            canvas.AddCircle(LayoutStyle.LayerDrilling, g.Cx, g.Cy, g.R,
                LayoutStyle.ColorEdgeHoleStroke, HoleStrokeWidth(g.Dia), LayoutStyle.ColorEdgeHoleFill);
            if (g.Dia >= 14.0)
            {
                canvas.AddCircle(LayoutStyle.LayerDrilling, g.Cx, g.Cy, g.R * 0.55,
                    LayoutStyle.ColorEdgeHoleStroke, 0.45, null);
            }
            var crossArm = g.R + Math.Min(0.40 + g.R * 0.08, 0.65);
            canvas.DrawCrosshair(LayoutStyle.LayerDrilling, g.Cx, g.Cy, crossArm, LayoutStyle.ColorEdgeHoleStroke);
            DrawHoleCallout(canvas, g.Hole.Index.ToString(), g.Cx, g.Cy, g.R,
                LayoutStyle.ColorEdgeHoleStroke, placed, geoms, bounds: null, preferBelow: false);
        }
    }

    private static void DrawCoordinateTicks(
        LayoutPageCanvas canvas,
        double px,
        double py,
        double pw,
        double ph,
        double wMm,
        double hMm,
        double scale,
        int baseW,
        int baseH,
        IReadOnlyList<LayoutHoleSpec> holes)
    {
        var us = new HashSet<double>();
        var vs = new HashSet<double>();
        foreach (var h in holes)
        {
            if (h.FaceNumber is 5 or 6)
            {
                us.Add(h.UMm);
                vs.Add(h.VMm);
            }
            else if (h.FaceNumber is 1 or 2)
            {
                us.Add(h.UMm);
            }
            else if (h.FaceNumber is 3 or 4)
            {
                vs.Add(h.UMm);
            }
        }

        var uEntries = us
            .Select(u => (Tx: baseW == 4 ? px + (wMm - u) * scale : px + u * scale, Val: u))
            .OrderBy(e => e.Tx);
        var lastX = double.NegativeInfinity;
        foreach (var (tx, u) in uEntries)
        {
            if (tx - lastX < 6.5) continue;
            canvas.AddLine(LayoutStyle.LayerAnnot, tx, py, tx, py - 2.0, LayoutStyle.ColorDim, 0.4);
            canvas.AddText(LayoutStyle.LayerAnnot, LayoutStyle.FormatNum(u), tx, py - 2.3,
                LayoutStyle.AnchorBottomCenter, size: 5.4, color: LayoutStyle.ColorDim, align: LayoutStyle.AlignCenter);
            lastX = tx;
        }

        var vEntries = vs
            .Select(v => (Ty: baseH == 2 ? py + v * scale : py + (hMm - v) * scale, Val: v))
            .OrderBy(e => e.Ty);
        var lastY = double.NegativeInfinity;
        foreach (var (ty, v) in vEntries)
        {
            if (ty - lastY < 5.0) continue;
            canvas.AddLine(LayoutStyle.LayerAnnot, px + pw, ty, px + pw + 2.0, ty, LayoutStyle.ColorDim, 0.4);
            canvas.AddText(LayoutStyle.LayerAnnot, LayoutStyle.FormatNum(v), px + pw + 2.3, ty,
                LayoutStyle.AnchorCenterLeft, size: 5.4, color: LayoutStyle.ColorDim);
            lastY = ty;
        }
    }

    private static double HolePaperRadius(double diaMm, double scale, double? maxR = null)
    {
        var d = Math.Max(diaMm, 1.0);
        var trueR = d / 2.0 * scale;
        var visualR = d <= 5.0 ? 0.55 + d / 5.0 * 0.30
            : d <= 8.0 ? 0.85 + (d - 5.0) / 3.0 * 0.55
            : d <= 15.0 ? 1.40 + (d - 8.0) / 7.0 * 0.85
            : d <= 35.0 ? 2.25 + (d - 15.0) / 20.0 * 1.45
            : 3.70 + (d - 35.0) * 0.05;
        var r = Math.Max(trueR, visualR);
        return maxR is { } cap ? Math.Min(r, cap) : r;
    }

    private static double HoleStrokeWidth(double diaMm) =>
        diaMm <= 6.0 ? 0.65 : diaMm <= 12.0 ? 0.85 : 1.05;

    private static void DrawDrillDiameterLegend(
        LayoutPageCanvas canvas,
        IReadOnlyList<LayoutHoleSpec> holes,
        double scale,
        double zx,
        double zy,
        double zw)
    {
        var diameters = holes
            .Select(h => Math.Round(h.DiameterMm, 2))
            .Where(d => d > 0)
            .Distinct()
            .OrderBy(d => d)
            .ToArray();
        if (diameters.Length == 0) return;

        var items = diameters.Select(d =>
        {
            var r = HolePaperRadius(d, scale, 3.2);
            var label = $"Ø{LayoutStyle.FormatNum(d)}";
            var labelW = LayoutStyle.EstimateTextWidthMm(label, 6.2);
            return (Dia: d, R: r, Label: label, ItemW: r * 2.0 + 1.4 + labelW);
        }).ToArray();

        const string prefix = "Свёрла:";
        var prefixW = LayoutStyle.EstimateTextWidthMm(prefix, 6.5) + 3.0;
        const double gapBetween = 3.5;
        var totalW = prefixW + items.Sum(i => i.ItemW) + gapBetween * Math.Max(items.Length - 1, 0);

        var maxR = items.Max(i => i.R);
        var cy = zy + Math.Max(3.5, maxR + 1.3);
        var curX = Math.Max(zx + zw - 3.0 - totalW, zx + 74.0);

        canvas.AddText(LayoutStyle.LayerAnnot, prefix, curX, cy,
            LayoutStyle.AnchorCenterLeft, size: 6.5, bold: true, color: LayoutStyle.ColorMuted);
        curX += prefixW;

        for (var idx = 0; idx < items.Length; idx++)
        {
            var it = items[idx];
            var cx = curX + it.R;
            canvas.AddCircle(LayoutStyle.LayerDrilling, cx, cy, it.R,
                LayoutStyle.ColorDim, HoleStrokeWidth(it.Dia), LayoutStyle.ColorPanelBg);
            if (it.Dia >= 14.0)
            {
                canvas.AddCircle(LayoutStyle.LayerDrilling, cx, cy, it.R * 0.55, LayoutStyle.ColorDim, 0.45, null);
            }
            canvas.AddText(LayoutStyle.LayerAnnot, it.Label, curX + it.R * 2.0 + 0.5, cy,
                LayoutStyle.AnchorCenterLeft, size: 6.2, bold: true, color: LayoutStyle.ColorInk);
            curX += it.ItemW + (idx < items.Length - 1 ? gapBetween : 0.0);
        }
    }

    private static void DrawHoleCallout(
        LayoutPageCanvas canvas,
        string text,
        double cx,
        double cy,
        double rPaper,
        string color,
        List<CalloutBox> placedLabels,
        HoleGeom[] allHoles,
        RectBounds? bounds,
        bool preferBelow)
    {
        const double fontSize = 5.5;
        var labelW = Math.Max(LayoutStyle.EstimateTextWidthMm(text, fontSize), 1.3);
        var labelH = fontSize * LayoutStyle.MmPerInch / 72.0 * 0.85;
        const double pad = 0.75;
        const double gap = 0.10;
        var diag = rPaper * 0.72;

        var topCand = (Lx: cx, Ly: cy - rPaper - gap, Anchor: LayoutStyle.AnchorBottomCenter, Align: LayoutStyle.AlignCenter);
        var botCand = (Lx: cx, Ly: cy + rPaper + gap, Anchor: LayoutStyle.AnchorTopCenter, Align: LayoutStyle.AlignCenter);
        var rightCand = (Lx: cx + rPaper + gap, Ly: cy, Anchor: LayoutStyle.AnchorCenterLeft, Align: LayoutStyle.AlignLeft);
        var leftCand = (Lx: cx - rPaper - gap, Ly: cy, Anchor: LayoutStyle.AnchorCenterRight, Align: LayoutStyle.AlignRight);

        (double Lx, double Ly, string Anchor, string Align)[] candidates = preferBelow
            ? [
                botCand, topCand, rightCand, leftCand,
                (cx + diag, cy - diag, LayoutStyle.AnchorBottomLeft, LayoutStyle.AlignLeft),
                (cx - diag, cy - diag, LayoutStyle.AnchorBottomRight, LayoutStyle.AlignRight),
                (cx + diag, cy + diag, LayoutStyle.AnchorTopLeft, LayoutStyle.AlignLeft),
                (cx - diag, cy + diag, LayoutStyle.AnchorTopRight, LayoutStyle.AlignRight)
            ]
            : [
                topCand, botCand, rightCand, leftCand,
                (cx + diag, cy - diag, LayoutStyle.AnchorBottomLeft, LayoutStyle.AlignLeft),
                (cx - diag, cy - diag, LayoutStyle.AnchorBottomRight, LayoutStyle.AlignRight),
                (cx + diag, cy + diag, LayoutStyle.AnchorTopLeft, LayoutStyle.AlignLeft),
                (cx - diag, cy + diag, LayoutStyle.AnchorTopRight, LayoutStyle.AlignRight)
            ];

        var bestIdx = 0;
        var bestScore = double.PositiveInfinity;
        var bestBox = default(CalloutBox);

        for (var idx = 0; idx < candidates.Length; idx++)
        {
            var c = candidates[idx];
            var box = EstimateCalloutBox(c.Lx, c.Ly, c.Anchor, labelW, labelH, pad);
            double score = idx;

            foreach (var pb in placedLabels)
            {
                if (box.X1 < pb.X2 + 0.45 && box.X2 > pb.X1 - 0.45 &&
                    box.Y1 < pb.Y2 + 0.40 && box.Y2 > pb.Y1 - 0.40)
                {
                    score += 1000.0;
                }
            }

            foreach (var hg in allHoles)
            {
                var nearestX = Math.Clamp(hg.Cx, box.X1, box.X2);
                var nearestY = Math.Clamp(hg.Cy, box.Y1, box.Y2);
                var dx = hg.Cx - nearestX;
                var dy = hg.Cy - nearestY;
                var minClear = hg.R + 0.45;
                if (dx * dx + dy * dy < minClear * minClear)
                {
                    score += 500.0;
                }
            }

            if (bounds is { } b)
            {
                if (box.X1 < b.MinX + 0.2 || box.X2 > b.MaxX - 0.2 ||
                    box.Y1 < b.MinY + 0.2 || box.Y2 > b.MaxY - 0.2)
                {
                    score += 200.0;
                }
            }

            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = idx;
                bestBox = box;
            }
        }

        var chosen = candidates[bestIdx];
        placedLabels.Add(bestBox);
        canvas.AddText(LayoutStyle.LayerAnnot, text, chosen.Lx, chosen.Ly,
            chosen.Anchor, size: fontSize, bold: true, color: color, align: chosen.Align);
    }

    private static CalloutBox EstimateCalloutBox(double lx, double ly, string anchor, double w, double h, double pad) =>
        anchor switch
        {
            LayoutStyle.AnchorBottomCenter => new CalloutBox(lx - w / 2.0, lx + w / 2.0, ly - pad - h, ly - pad),
            LayoutStyle.AnchorTopCenter => new CalloutBox(lx - w / 2.0, lx + w / 2.0, ly + pad, ly + pad + h),
            LayoutStyle.AnchorCenterLeft => new CalloutBox(lx + pad, lx + pad + w, ly - h / 2.0, ly + h / 2.0),
            LayoutStyle.AnchorCenterRight => new CalloutBox(lx - pad - w, lx - pad, ly - h / 2.0, ly + h / 2.0),
            LayoutStyle.AnchorBottomLeft => new CalloutBox(lx + pad, lx + pad + w, ly - pad - h, ly - pad),
            LayoutStyle.AnchorBottomRight => new CalloutBox(lx - pad - w, lx - pad, ly - pad - h, ly - pad),
            LayoutStyle.AnchorTopLeft => new CalloutBox(lx + pad, lx + pad + w, ly + pad, ly + pad + h),
            _ => new CalloutBox(lx - pad - w, lx - pad, ly + pad, ly + pad + h)
        };

    private static int HolesFirstPageFor(LayoutUniquePanelSpec panel)
    {
        var cardH = BuildPanelInfoCardLayout(panel, 1.0, PanelInfoCardWMm).Height;
        var holesMaxH = PanelRightColMaxHMm - cardH - PanelCardHolesGapMm;
        var maxRows = Math.Max((int)Math.Floor((holesMaxH - 6.2 - 5.5) / 4.6), 5);
        return Math.Min(HolesRowsFirstPage, maxRows);
    }

    private static PanelInfoLayout BuildPanelInfoCardLayout(LayoutUniquePanelSpec panel, double scaleDenom, double w)
    {
        var usableW = Math.Max(w - 5.0, 20.0);
        var containersRaw = string.Join(", ", panel.ContainerNames.Select(n => n.Trim()).Where(n => n.Length > 0));
        if (containersRaw.Length == 0) containersRaw = "—";
        var scaleStr = Math.Abs(scaleDenom - Math.Round(scaleDenom)) < 0.001
            ? $"1:{(int)Math.Round(scaleDenom)}"
            : $"1:{LayoutStyle.FormatNum(scaleDenom)}";
        var baseStr = string.IsNullOrEmpty(panel.BaseSummary) ? "3·В1, 1·Ш1, 6·Низ" : panel.BaseSummary;
        var edgeRaw = string.IsNullOrEmpty(panel.EdgeSummary) ? "—" : panel.EdgeSummary;

        (string Text, bool Bold, string Color, bool Wrap)[] entries =
        [
            ($"Контейнер: {containersRaw}", false, LayoutStyle.ColorInk, true),
            ($"Готовый: {LayoutStyle.FormatNum(panel.WidthMm)} × {LayoutStyle.FormatNum(panel.HeightMm)} × {LayoutStyle.FormatNum(panel.ThicknessMm)} мм", false, LayoutStyle.ColorInk, false),
            ($"Распил: {LayoutStyle.FormatNum(panel.CutWidthMm)} × {LayoutStyle.FormatNum(panel.CutHeightMm)} мм  |  Масштаб {scaleStr}", false, LayoutStyle.ColorInk, false),
            ($"Кромка: {edgeRaw}", false, LayoutStyle.ColorInk, true),
            ($"База (0,0): {baseStr}", false, LayoutStyle.ColorAxis, false),
            ($"Отверстий: {panel.Holes.Count} шт.  |  Вырезов: {panel.Cutouts.Count} шт.  |  Деталей: {panel.Quantity} шт.", true, LayoutStyle.ColorInk, false)
        ];

        var displayLines = new List<PanelInfoLine>();
        var relY = 9.5;
        for (var eIdx = 0; eIdx < entries.Length; eIdx++)
        {
            if (eIdx > 0) relY += 4.4;
            var entry = entries[eIdx];
            var wrapped = entry.Wrap
                ? LayoutStyle.WrapText(entry.Text, usableW, PanelInfoFontSize).Split('\n')
                : [entry.Text];
            for (var lIdx = 0; lIdx < wrapped.Length; lIdx++)
            {
                if (lIdx > 0) relY += 3.5;
                displayLines.Add(new PanelInfoLine(wrapped[lIdx], relY, entry.Bold, entry.Color));
            }
        }

        var height = Math.Max(PanelInfoCardMinHMm, relY + 3.2);
        return new PanelInfoLayout(displayLines, height);
    }

    private static double DrawPanelInfoCard(
        LayoutPageCanvas canvas,
        LayoutUniquePanelSpec panel,
        double scaleDenom,
        double x,
        double y,
        double w)
    {
        var layout = BuildPanelInfoCardLayout(panel, scaleDenom, w);
        var h = layout.Height;

        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, h, LayoutStyle.ColorBorder, 0.6, LayoutStyle.ColorPanelBg);
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 6.5, LayoutStyle.ColorBorder, 0.5, LayoutStyle.ColorHeaderBg);
        canvas.AddText(LayoutStyle.LayerAnnot, $"Параметры детали {panel.Code}", x + 2.5, y + 3.25,
            LayoutStyle.AnchorCenterLeft, size: 7.5, bold: true, color: LayoutStyle.ColorInk);

        foreach (var line in layout.Lines)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, line.Text, x + 2.5, y + line.RelY,
                LayoutStyle.AnchorCenterLeft, size: PanelInfoFontSize, bold: line.Bold, color: line.Color);
        }

        return h;
    }

    private static void DrawHolesTable(
        LayoutPageCanvas canvas,
        LayoutHoleSpec[] holes,
        double x,
        double y,
        double w,
        double maxH,
        string emptyMessage,
        bool truncatedNote)
    {
        if (holes.Length == 0)
        {
            if (string.IsNullOrEmpty(emptyMessage)) return;
            canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 18.0, LayoutStyle.ColorGrid, 0.5, LayoutStyle.ColorPanelBg);
            canvas.AddText(LayoutStyle.LayerAnnot, emptyMessage, x + w / 2.0, y + 9.0,
                LayoutStyle.AnchorCenterCenter, size: 8.0, color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);
            return;
        }

        string[] headers = ["№", "Грань", "U, мм", "V, мм", "Ø×Гл.", "Тип"];
        double[] baseWidths = [8.5, 16.5, 14.5, 14.5, 18.5, 19.5];
        var scaleW = w / baseWidths.Sum();
        var colWidths = baseWidths.Select(cw => cw * scaleW).ToArray();

        var footerSpace = truncatedNote ? 5.5 : 0.0;
        const double headerH = 6.2;
        var rowH = Math.Min(5.1, (maxH - headerH - footerSpace) / Math.Max(holes.Length, 1));
        var rowHeights = new double[holes.Length + 1];
        rowHeights[0] = headerH;
        for (var i = 1; i < rowHeights.Length; i++) rowHeights[i] = rowH;

        var cells = new List<IReadOnlyList<LayoutRenderTableCell>>(holes.Length + 1);
        cells.Add(headers.Select(h => new LayoutRenderTableCell(h, 6.4, true, LayoutStyle.ColorInk, LayoutStyle.AlignCenter, LayoutStyle.ColorTableHeaderBg)).ToArray());

        for (var idx = 0; idx < holes.Length; idx++)
        {
            var hole = holes[idx];
            var bg = idx % 2 == 1 ? LayoutStyle.ColorPanelBg : LayoutStyle.ColorWhite;
            var faceStr = $"{hole.FaceNumber}:{hole.FaceCode}";
            var diaStr = $"Ø{LayoutStyle.FormatNum(hole.DiameterMm)}×{LayoutStyle.FormatNum(hole.DepthMm)}";
            var kindStr = HoleKindLabels.TryGetValue(hole.Kind, out var mapped) ? mapped : hole.Kind;
            var faceColor = hole.FaceNumber switch
            {
                5 => LayoutStyle.ColorFace5Stroke,
                6 => LayoutStyle.ColorFace6Stroke,
                _ => LayoutStyle.ColorEdgeHoleStroke
            };

            string[] vals =
            [
                hole.Index.ToString(),
                faceStr,
                LayoutStyle.FormatNum(hole.UMm),
                LayoutStyle.FormatNum(hole.VMm),
                diaStr,
                kindStr
            ];

            var rowCells = new LayoutRenderTableCell[headers.Length];
            for (var ci = 0; ci < headers.Length; ci++)
            {
                var align = ci == 5 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
                var color = ci is 0 or 1 ? faceColor : LayoutStyle.ColorInk;
                rowCells[ci] = new LayoutRenderTableCell(vals[ci], 6.2, ci == 0, color, align, bg);
            }
            cells.Add(rowCells);
        }

        var totalH = headerH + rowH * holes.Length;
        canvas.AddTable(LayoutStyle.LayerAnnot, x, y, w, totalH, colWidths, rowHeights, cells);

        if (truncatedNote)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, "Продолжение таблицы отверстий см. на следующем листе →",
                x + w, y + totalH + 3.2, LayoutStyle.AnchorCenterRight, size: 6.5, bold: true,
                color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignRight);
        }
    }

    private sealed record HoleGeom(LayoutHoleSpec Hole, double Cx, double Cy, double Dia, double R);
    private readonly record struct CalloutBox(double X1, double X2, double Y1, double Y2);
    private readonly record struct RectBounds(double MinX, double MinY, double MaxX, double MaxY);
    private sealed record PanelInfoLine(string Text, double RelY, bool Bold, string Color);
    private sealed record PanelInfoLayout(List<PanelInfoLine> Lines, double Height);
}
