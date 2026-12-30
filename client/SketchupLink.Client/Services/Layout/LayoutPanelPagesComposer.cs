namespace SketchupLink.Client.Services.Layout;

/// <summary>
/// Composes the individual deduplicated panel technical drawing pages:
/// orthographic flat-face map (faces 5 &amp; 6), 4 unfolded edge strips (Ш1, Ш2, В1, В2),
/// edge banding indicators, through-cutouts with callouts, hole circles with anti-collision
/// callouts, coordinate ticks for both holes and cutouts, info card, and paginated hole
/// and cutout coordinate tables.
/// </summary>
internal sealed class LayoutPanelPagesComposer
{
    private const int HolesRowsFirstPage = 25;
    private const int HolesRowsContPage = 32;
    private const int CutoutsRowsFirstPage = 25;
    private const int CutoutsRowsContPage = 30;

    private const double PanelInfoCardWMm = 92.0;
    private const double PanelInfoCardMinHMm = 36.5;
    private const double PanelInfoFontSize = 6.6;
    private const double PanelRightColMaxHMm = 172.0;
    private const double PanelCardHolesGapMm = 3.0;

    private const double TableTitleHMm = 4.6;
    private const double TableHeaderHMm = 6.2;
    private const double TableFooterHMm = 5.5;
    private const double TableMinRowHMm = 4.6;
    private const double TableMaxRowHMm = 5.1;
    private const double TablesStackGapMm = 3.6;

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
    private readonly PanelTablesPlan[] _plans;

    public LayoutPanelPagesComposer(LayoutDrawingSpec spec)
    {
        _spec = spec;
        _plans = _spec.UniquePanels.Select(BuildPanelTablesPlan).ToArray();
    }

    public int TotalPageCount => _plans.Sum(p => p.TotalPageCount);

    public int BuildPages(List<LayoutRenderPage> pages, int startPageNum, int totalPages)
    {
        var pageNum = startPageNum;

        for (var pIdx = 0; pIdx < _spec.UniquePanels.Count; pIdx++)
        {
            var panel = _spec.UniquePanels[pIdx];
            var plan = _plans[pIdx];

            var canvas = new LayoutPageCanvas(
                $"{panel.Code} ({LayoutStyle.FormatNum(panel.WidthMm)}x{LayoutStyle.FormatNum(panel.HeightMm)}) ×{panel.Quantity}");
            var headerTitle =
                $"{panel.Code}  ·  {LayoutStyle.FormatNum(panel.WidthMm)} × {LayoutStyle.FormatNum(panel.HeightMm)} × {LayoutStyle.FormatNum(panel.ThicknessMm)} мм  (распил {LayoutStyle.FormatNum(panel.CutWidthMm)} × {LayoutStyle.FormatNum(panel.CutHeightMm)} мм)";

            canvas.DrawPageFrame(headerTitle, _spec.GeneratedAtIso, pageNum, totalPages, $"Кол-во: {panel.Quantity} шт.");

            var scaleDenom = DrawOrthographicMap(canvas, panel, 13.0, 25.0, 175.0, 172.0);

            var cardH = DrawPanelInfoCard(canvas, panel, scaleDenom, 192.0, 25.0, PanelInfoCardWMm);
            var tablesY = 25.0 + cardH + PanelCardHolesGapMm;
            var tablesMaxH = Math.Max(25.0 + PanelRightColMaxHMm - tablesY, 20.0);

            DrawFirstPageRightTables(canvas, panel, plan, 192.0, tablesY, PanelInfoCardWMm, tablesMaxH);

            pages.Add(canvas.Build());
            pageNum++;

            if (panel.Holes.Count > plan.FirstPageHoles)
            {
                var remainingHoles = panel.Holes.Skip(plan.FirstPageHoles).ToArray();
                var contIdx = 0;
                for (var offset = 0; offset < remainingHoles.Length; offset += HolesRowsContPage)
                {
                    var chunk = remainingHoles.Skip(offset).Take(HolesRowsContPage).ToArray();
                    var contCanvas = new LayoutPageCanvas($"{panel.Code} отв. ({contIdx + 2})");
                    contCanvas.DrawPageFrame(
                        $"{panel.Code} — Таблица отверстий (продолжение {contIdx + 2})",
                        _spec.GeneratedAtIso, pageNum, totalPages, $"Кол-во: {panel.Quantity} шт.");
                    DrawHolesTable(contCanvas, chunk, 13.0, 25.0, 271.0, 172.0,
                        sectionTitle: null,
                        emptyMessage: string.Empty,
                        footerNote: null);
                    pages.Add(contCanvas.Build());
                    pageNum++;
                    contIdx++;
                }
            }

            if (panel.Cutouts.Count > plan.FirstPageCutouts)
            {
                var remainingCutouts = panel.Cutouts.Skip(plan.FirstPageCutouts).ToArray();
                var contIdx = 0;
                var hadFirstPageRows = plan.FirstPageCutouts > 0;
                for (var offset = 0; offset < remainingCutouts.Length; offset += CutoutsRowsContPage)
                {
                    var chunk = remainingCutouts.Skip(offset).Take(CutoutsRowsContPage).ToArray();
                    var tabName = hadFirstPageRows
                        ? $"{panel.Code} выр. ({contIdx + 2})"
                        : contIdx == 0
                            ? $"{panel.Code} выр."
                            : $"{panel.Code} выр. ({contIdx + 1})";
                    var pageTitle = hadFirstPageRows
                        ? $"{panel.Code} — Таблица вырезов (продолжение {contIdx + 2})"
                        : contIdx == 0
                            ? $"{panel.Code} — Таблица вырезов"
                            : $"{panel.Code} — Таблица вырезов (продолжение {contIdx + 1})";

                    var contCanvas = new LayoutPageCanvas(tabName);
                    contCanvas.DrawPageFrame(
                        pageTitle,
                        _spec.GeneratedAtIso, pageNum, totalPages, $"Кол-во: {panel.Quantity} шт.");
                    DrawCutoutsTable(contCanvas, panel, chunk, 13.0, 25.0, 271.0, 172.0,
                        sectionTitle: null,
                        footerNote: null);
                    pages.Add(contCanvas.Build());
                    pageNum++;
                    contIdx++;
                }
            }
        }

        return pageNum;
    }

    private static PanelTablesPlan BuildPanelTablesPlan(LayoutUniquePanelSpec panel)
    {
        var cardH = BuildPanelInfoCardLayout(panel, 1.0, PanelInfoCardWMm).Height;
        var availH = Math.Max(PanelRightColMaxHMm - cardH - PanelCardHolesGapMm, 20.0);

        var hCount = panel.Holes.Count;
        var cCount = panel.Cutouts.Count;

        if (hCount == 0 && cCount == 0)
        {
            return new PanelTablesPlan(0, 0, ShowHolesTitle: false, ShowCutoutsTitle: false, HolesContPages: 0, CutoutsContPages: 0);
        }

        if (hCount > 0 && cCount == 0)
        {
            var maxAll = FitTableRows(availH, HolesRowsFirstPage, hasTitle: false, hasFooter: false);
            var firstH = hCount <= maxAll
                ? hCount
                : Math.Min(hCount, Math.Max(FitTableRows(availH, HolesRowsFirstPage, hasTitle: false, hasFooter: true), 5));
            var contH = CeilDiv(hCount - firstH, HolesRowsContPage);
            return new PanelTablesPlan(firstH, 0, ShowHolesTitle: false, ShowCutoutsTitle: false, HolesContPages: contH, CutoutsContPages: 0);
        }

        if (hCount == 0 && cCount > 0)
        {
            var maxAll = FitTableRows(availH, CutoutsRowsFirstPage, hasTitle: true, hasFooter: false);
            var firstC = cCount <= maxAll
                ? cCount
                : Math.Min(cCount, Math.Max(FitTableRows(availH, CutoutsRowsFirstPage, hasTitle: true, hasFooter: true), 5));
            var contC = CeilDiv(cCount - firstC, CutoutsRowsContPage);
            return new PanelTablesPlan(0, firstC, ShowHolesTitle: false, ShowCutoutsTitle: true, HolesContPages: 0, CutoutsContPages: contC);
        }

        // Both holes and cutouts are present
        var minHolesAll = MinTableHeight(hCount, hasTitle: true, hasFooter: false);
        var minCutoutsAll = MinTableHeight(cCount, hasTitle: true, hasFooter: false);

        // 1. Both complete tables fit on page 1
        if (minHolesAll + TablesStackGapMm + minCutoutsAll <= availH)
        {
            return new PanelTablesPlan(hCount, cCount, ShowHolesTitle: true, ShowCutoutsTitle: true, HolesContPages: 0, CutoutsContPages: 0);
        }

        // 2. All holes fit on top + at least 3 cutout rows (with continuation note) below
        if (minHolesAll + TablesStackGapMm + MinTableHeight(Math.Min(cCount, 3), hasTitle: true, hasFooter: true) <= availH)
        {
            var remForCutouts = availH - minHolesAll - TablesStackGapMm;
            var firstC = Math.Min(cCount, Math.Max(FitTableRows(remForCutouts, CutoutsRowsFirstPage, hasTitle: true, hasFooter: true), 3));
            var contC = CeilDiv(cCount - firstC, CutoutsRowsContPage);
            return new PanelTablesPlan(hCount, firstC, ShowHolesTitle: true, ShowCutoutsTitle: true, HolesContPages: 0, CutoutsContPages: contC);
        }

        // 3. All cutouts fit at bottom + at least 5 hole rows (with continuation note) on top
        if (minCutoutsAll + TablesStackGapMm + MinTableHeight(Math.Min(hCount, 5), hasTitle: true, hasFooter: true) <= availH)
        {
            var remForHoles = availH - minCutoutsAll - TablesStackGapMm;
            var firstH = Math.Min(hCount, Math.Max(FitTableRows(remForHoles, HolesRowsFirstPage, hasTitle: true, hasFooter: true), 5));
            var contH = CeilDiv(hCount - firstH, HolesRowsContPage);
            return new PanelTablesPlan(firstH, cCount, ShowHolesTitle: true, ShowCutoutsTitle: true, HolesContPages: contH, CutoutsContPages: 0);
        }

        // 4. Both tables are large: fill page 1 with holes and place cutouts on dedicated continuation page(s)
        var maxHolesWithFooter = Math.Min(hCount, Math.Max(FitTableRows(availH, HolesRowsFirstPage, hasTitle: true, hasFooter: true), 5));
        var holesCont = CeilDiv(hCount - maxHolesWithFooter, HolesRowsContPage);
        var cutoutsCont = CeilDiv(cCount, CutoutsRowsContPage);
        return new PanelTablesPlan(maxHolesWithFooter, 0, ShowHolesTitle: true, ShowCutoutsTitle: false, HolesContPages: holesCont, CutoutsContPages: cutoutsCont);
    }

    private static void DrawFirstPageRightTables(
        LayoutPageCanvas canvas,
        LayoutUniquePanelSpec panel,
        PanelTablesPlan plan,
        double x,
        double y,
        double w,
        double maxH)
    {
        var hCount = panel.Holes.Count;
        var cCount = panel.Cutouts.Count;

        if (hCount == 0 && cCount == 0)
        {
            DrawEmptyNotice(canvas, x, y, w, "Присадка и вырезы отсутствуют");
            return;
        }

        if (plan.FirstPageHoles > 0 && plan.FirstPageCutouts == 0)
        {
            var holesSlice = panel.Holes.Take(plan.FirstPageHoles).ToArray();
            var holesTruncated = hCount > plan.FirstPageHoles;
            string? footerNote = (holesTruncated, cCount > 0) switch
            {
                (true, true) => $"Продолжение отв. и таблицу вырезов ({cCount} шт.) см. далее →",
                (true, false) => "Продолжение таблицы отверстий см. на следующем листе →",
                (false, true) => $"Таблицу вырезов ({cCount} шт.) см. на следующем листе →",
                _ => null
            };
            var title = plan.ShowHolesTitle ? $"Присадка ({hCount} отв.)" : null;
            DrawHolesTable(canvas, holesSlice, x, y, w, maxH, title, emptyMessage: string.Empty, footerNote);
            return;
        }

        if (plan.FirstPageHoles == 0 && plan.FirstPageCutouts > 0)
        {
            var cutoutsSlice = panel.Cutouts.Take(plan.FirstPageCutouts).ToArray();
            var footerNote = cCount > plan.FirstPageCutouts
                ? "Продолжение таблицы вырезов см. на следующем листе →"
                : null;
            var title = $"Вырезы ({cCount} шт.)";
            DrawCutoutsTable(canvas, panel, cutoutsSlice, x, y, w, maxH, title, footerNote);
            return;
        }

        // Both holes and cutouts appear on page 1
        var firstHoles = panel.Holes.Take(plan.FirstPageHoles).ToArray();
        var firstCutouts = panel.Cutouts.Take(plan.FirstPageCutouts).ToArray();
        var holesHaveFooter = hCount > plan.FirstPageHoles;
        var cutoutsHaveFooter = cCount > plan.FirstPageCutouts;

        var holesFooter = holesHaveFooter ? "Продолжение таблицы отверстий см. на следующем листе →" : null;
        var cutoutsFooter = cutoutsHaveFooter ? "Продолжение таблицы вырезов см. на следующем листе →" : null;

        var prefHolesH = PreferredTableHeight(firstHoles.Length, hasTitle: true, hasFooter: holesHaveFooter);
        var prefCutoutsH = PreferredTableHeight(firstCutouts.Length, hasTitle: true, hasFooter: cutoutsHaveFooter);
        var minCutoutsH = MinTableHeight(firstCutouts.Length, hasTitle: true, hasFooter: cutoutsHaveFooter);
        var minHolesH = MinTableHeight(firstHoles.Length, hasTitle: true, hasFooter: holesHaveFooter);

        double holesAllocH;
        if (prefHolesH + TablesStackGapMm + prefCutoutsH <= maxH)
        {
            holesAllocH = prefHolesH;
        }
        else if (!holesHaveFooter && !cutoutsHaveFooter)
        {
            var totalOverhead = (TableTitleHMm + TableHeaderHMm) * 2.0 + TablesStackGapMm;
            var sharedRowH = Math.Clamp((maxH - totalOverhead) / Math.Max(firstHoles.Length + firstCutouts.Length, 1), TableMinRowHMm, TableMaxRowHMm);
            holesAllocH = TableTitleHMm + TableHeaderHMm + firstHoles.Length * sharedRowH;
        }
        else if (!holesHaveFooter)
        {
            holesAllocH = Math.Clamp(prefHolesH, minHolesH, Math.Max(minHolesH, maxH - TablesStackGapMm - minCutoutsH));
        }
        else
        {
            var cutoutsTarget = Math.Clamp(prefCutoutsH, minCutoutsH, Math.Max(minCutoutsH, maxH - TablesStackGapMm - minHolesH));
            holesAllocH = Math.Max(minHolesH, maxH - TablesStackGapMm - cutoutsTarget);
        }

        var usedHolesH = DrawHolesTable(canvas, firstHoles, x, y, w, holesAllocH,
            sectionTitle: $"Присадка ({hCount} отв.)",
            emptyMessage: string.Empty,
            footerNote: holesFooter);

        var cutoutsY = y + usedHolesH + TablesStackGapMm;
        var cutoutsAvailH = Math.Max(y + maxH - cutoutsY, 16.0);
        DrawCutoutsTable(canvas, panel, firstCutouts, x, cutoutsY, w, cutoutsAvailH,
            sectionTitle: $"Вырезы ({cCount} шт.)",
            footerNote: cutoutsFooter);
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

        var panelBounds = new RectBounds(px, py, px + pw, py + ph);

        // 3.5. Flat-face through-cutouts geometry (drawn before holes so holes sit cleanly on top)
        var flatCutouts = panel.Cutouts.Where(c => c.FaceNumber is 5 or 6).ToArray();
        var flatCutoutGeoms = flatCutouts.Length > 0
            ? DrawFlatCutoutsGeometry(canvas, flatCutouts, wMm, hMm, scale, XPaper, YPaper, panelBounds)
            : [];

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
                    : flatCutouts.Length > 0
                        ? "Пласть: сквозные вырезы (без присадки)"
                        : "Пласть: без присадки и вырезов";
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

        // 4.5. Cutout callout labels (В-1, В-2…) sharing anti-collision list with hole labels
        foreach (var cg in flatCutoutGeoms)
        {
            DrawCutoutCallout(canvas, cg, placedLabels, flatHoleGeoms, flatCutoutGeoms, panelBounds);
        }

        // 5. Four unfolded edge strips (Ш1, Ш2, В1, В2)
        DrawHorizontalEdgeStrip(canvas,
            code: baseH == 1 ? "1: Ш1 [база]" : "1: Ш1", edgeMm: panel.Edge1Mm,
            sx: px, sy: py + ph + stripGap, sw: pw, sh: stripT,
            spanMm: wMm, tMm: tMm, scale: scale, baseW: baseW, baseT: baseT,
            flipV: true, bandOnBottom: true,
            holes: panel.Holes.Where(h => h.FaceNumber == 1).ToArray(),
            cutouts: panel.Cutouts.Where(c => c.FaceNumber == 1).ToArray());

        DrawHorizontalEdgeStrip(canvas,
            code: baseH == 2 ? "2: Ш2 [база]" : "2: Ш2", edgeMm: panel.Edge2Mm,
            sx: px, sy: py - stripGap - stripT, sw: pw, sh: stripT,
            spanMm: wMm, tMm: tMm, scale: scale, baseW: baseW, baseT: baseT,
            flipV: false, bandOnBottom: false,
            holes: panel.Holes.Where(h => h.FaceNumber == 2).ToArray(),
            cutouts: panel.Cutouts.Where(c => c.FaceNumber == 2).ToArray());

        DrawVerticalEdgeStrip(canvas,
            code: baseW == 3 ? "3: В1 [база]" : "3: В1", edgeMm: panel.Edge3Mm,
            sx: px - stripGap - stripT, sy: py, sw: stripT, sh: ph,
            spanMm: hMm, tMm: tMm, scale: scale, baseH: baseH, baseT: baseT,
            flipV: false, bandOnLeft: true,
            holes: panel.Holes.Where(h => h.FaceNumber == 3).ToArray(),
            cutouts: panel.Cutouts.Where(c => c.FaceNumber == 3).ToArray());

        DrawVerticalEdgeStrip(canvas,
            code: baseW == 4 ? "4: В2 [база]" : "4: В2", edgeMm: panel.Edge4Mm,
            sx: px + pw + stripGap, sy: py, sw: stripT, sh: ph,
            spanMm: hMm, tMm: tMm, scale: scale, baseH: baseH, baseT: baseT,
            flipV: true, bandOnLeft: false,
            holes: panel.Holes.Where(h => h.FaceNumber == 4).ToArray(),
            cutouts: panel.Cutouts.Where(c => c.FaceNumber == 4).ToArray());

        // 6. Overall dimensions
        var dimY = py + ph + stripGap + stripT + 6.5;
        canvas.DrawHorizontalDimension(LayoutStyle.LayerAnnot, px, px + pw, dimY,
            py + ph + stripGap + stripT + 1.0, $"{LayoutStyle.FormatNum(wMm)} мм");

        var dimX = px - stripGap - stripT - 6.5;
        canvas.DrawVerticalDimension(LayoutStyle.LayerAnnot, py, py + ph, dimX,
            px - stripGap - stripT - 1.0, $"{LayoutStyle.FormatNum(hMm)} мм");

        // 7. Coordinate ticks (holes + cutouts)
        DrawCoordinateTicks(canvas, px, py, pw, ph, wMm, hMm, scale, baseW, baseH, panel.Holes, panel.Cutouts);

        return scaleDenom;
    }

    private static CutoutGeom[] DrawFlatCutoutsGeometry(
        LayoutPageCanvas canvas,
        LayoutCutoutShapeSpec[] cutouts,
        double wMm,
        double hMm,
        double scale,
        Func<double, double> xPaper,
        Func<double, double> yPaper,
        RectBounds panelBounds)
    {
        var result = new List<CutoutGeom>(cutouts.Length);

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
                    double cornerU = 0, cornerV = 0;
                    for (var i = 0; i <= segs; i++)
                    {
                        double a, cx, cy;
                        switch (c.Corner)
                        {
                            case "u0_v0":
                                a = 1.5 * Math.PI - 0.5 * Math.PI * i / segs;
                                cx = r; cy = r;
                                cornerU = 0; cornerV = 0;
                                break;
                            case "u1_v0":
                                a = -0.5 * Math.PI * i / segs;
                                cx = wMm - r; cy = r;
                                cornerU = wMm; cornerV = 0;
                                break;
                            case "u1_v1":
                                a = 0.5 * Math.PI - 0.5 * Math.PI * i / segs;
                                cx = wMm - r; cy = hMm - r;
                                cornerU = wMm; cornerV = hMm;
                                break;
                            case "u0_v1":
                                a = Math.PI - 0.5 * Math.PI * i / segs;
                                cx = r; cy = hMm - r;
                                cornerU = 0; cornerV = hMm;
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

                    var mid = arcPts[segs / 2];
                    var midX = xPaper(mid.U);
                    var midY = yPaper(mid.V);
                    var corX = xPaper(cornerU);
                    var corY = yPaper(cornerV);
                    var box = new RectBounds(
                        Math.Min(midX, corX), Math.Min(midY, corY),
                        Math.Max(midX, corX), Math.Max(midY, corY));
                    var preferSide = ResolveInwardPreference(box, panelBounds);
                    result.Add(new CutoutGeom(c, $"В-{c.Index}", midX, midY, box, AllowInside: false, preferSide));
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
                    var minX = Math.Min(x1, x2);
                    var minY = Math.Min(y1, y2);
                    var rw = Math.Abs(x2 - x1);
                    var rh = Math.Abs(y2 - y1);

                    if (c.CornerRadiusMm is { } cr && cr > 0.1)
                    {
                        canvas.AddRect(LayoutStyle.LayerDrilling, minX, minY, rw, rh,
                            strokeColor: null, strokeWidth: 0, fillColor: LayoutStyle.ColorCutoutFill);
                        DrawRoundedRectOutline(canvas, u0, v0, u0 + wu, v0 + hv, cr, xPaper, yPaper);
                    }
                    else
                    {
                        canvas.AddRect(LayoutStyle.LayerDrilling, minX, minY, rw, rh,
                            LayoutStyle.ColorCutoutStroke, 0.9, LayoutStyle.ColorCutoutFill);
                    }

                    var box = new RectBounds(minX, minY, minX + rw, minY + rh);
                    var preferSide = ResolveInwardPreference(box, panelBounds);
                    result.Add(new CutoutGeom(c, $"В-{c.Index}", minX + rw / 2.0, minY + rh / 2.0, box, AllowInside: true, preferSide));
                    break;
                }
                case "circle":
                {
                    var cu = c.UMm ?? 0;
                    var cv = c.VMm ?? 0;
                    var r = c.RadiusMm ?? 0;
                    if (r <= 0.1) continue;

                    var cx = xPaper(cu);
                    var cy = yPaper(cv);
                    var rPaper = r * scale;
                    canvas.AddCircle(LayoutStyle.LayerDrilling, cx, cy, rPaper,
                        LayoutStyle.ColorCutoutStroke, 0.9, LayoutStyle.ColorCutoutFill);
                    var crossArm = rPaper >= 3.0 ? Math.Min(rPaper * 0.35, 2.2) : rPaper + 0.55;
                    canvas.DrawCrosshair(LayoutStyle.LayerDrilling, cx, cy, crossArm, LayoutStyle.ColorCutoutStroke);

                    var box = new RectBounds(cx - rPaper, cy - rPaper, cx + rPaper, cy + rPaper);
                    var preferSide = ResolveInwardPreference(box, panelBounds);
                    result.Add(new CutoutGeom(c, $"В-{c.Index}", cx, cy, box, AllowInside: rPaper >= 3.8, preferSide));
                    break;
                }
            }
        }

        return result.ToArray();
    }

    private static void DrawRoundedRectOutline(
        LayoutPageCanvas canvas,
        double u0,
        double v0,
        double u1,
        double v1,
        double cornerRadiusMm,
        Func<double, double> xPaper,
        Func<double, double> yPaper)
    {
        var r = Math.Min(cornerRadiusMm, Math.Min((u1 - u0) / 2.0, (v1 - v0) / 2.0));
        if (r <= 0.1)
        {
            var x1 = xPaper(u0);
            var x2 = xPaper(u1);
            var y1 = yPaper(v0);
            var y2 = yPaper(v1);
            canvas.AddRect(LayoutStyle.LayerDrilling,
                Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1),
                LayoutStyle.ColorCutoutStroke, 0.9, null);
            return;
        }

        const int segs = 6;
        var pts = new List<(double U, double V)>((segs + 1) * 4);
        for (var i = 0; i <= segs; i++)
        {
            var a = Math.PI + 0.5 * Math.PI * i / segs;
            pts.Add((u0 + r + r * Math.Cos(a), v0 + r + r * Math.Sin(a)));
        }
        for (var i = 0; i <= segs; i++)
        {
            var a = 1.5 * Math.PI + 0.5 * Math.PI * i / segs;
            pts.Add((u1 - r + r * Math.Cos(a), v0 + r + r * Math.Sin(a)));
        }
        for (var i = 0; i <= segs; i++)
        {
            var a = 0.5 * Math.PI * i / segs;
            pts.Add((u1 - r + r * Math.Cos(a), v1 - r + r * Math.Sin(a)));
        }
        for (var i = 0; i <= segs; i++)
        {
            var a = 0.5 * Math.PI + 0.5 * Math.PI * i / segs;
            pts.Add((u0 + r + r * Math.Cos(a), v1 - r + r * Math.Sin(a)));
        }

        for (var i = 0; i < pts.Count; i++)
        {
            var p1 = pts[i];
            var p2 = pts[(i + 1) % pts.Count];
            canvas.AddLine(LayoutStyle.LayerDrilling,
                xPaper(p1.U), yPaper(p1.V),
                xPaper(p2.U), yPaper(p2.V),
                LayoutStyle.ColorCutoutStroke, 0.9);
        }
    }

    private static CalloutDirection ResolveInwardPreference(RectBounds box, RectBounds panelBounds)
    {
        const double edgeTol = 0.6;
        if (box.MinY <= panelBounds.MinY + edgeTol) return CalloutDirection.Below;
        if (box.MaxY >= panelBounds.MaxY - edgeTol) return CalloutDirection.Above;
        if (box.MinX <= panelBounds.MinX + edgeTol) return CalloutDirection.Right;
        if (box.MaxX >= panelBounds.MaxX - edgeTol) return CalloutDirection.Left;
        return CalloutDirection.Above;
    }

    private static void DrawCutoutCallout(
        LayoutPageCanvas canvas,
        CutoutGeom cg,
        List<CalloutBox> placedLabels,
        HoleGeom[] allHoles,
        CutoutGeom[] allCutouts,
        RectBounds? bounds)
    {
        const double fontSize = 5.4;
        var labelW = Math.Max(LayoutStyle.EstimateTextWidthMm(cg.Label, fontSize), 2.8);
        var labelH = fontSize * LayoutStyle.MmPerInch / 72.0 * 0.88;
        const double pad = 0.55;
        const double gap = 0.45;

        var bw = cg.Box.MaxX - cg.Box.MinX;
        var bh = cg.Box.MaxY - cg.Box.MinY;

        // 1. Prefer placing label centered inside the cutout if it fits comfortably with no collisions
        if (cg.AllowInside && bw >= labelW + 1.4 && bh >= labelH + 1.1)
        {
            var centerBox = new CalloutBox(
                cg.Cx - labelW / 2.0, cg.Cx + labelW / 2.0,
                cg.Cy - labelH / 2.0, cg.Cy + labelH / 2.0);
            var blocked = false;
            foreach (var pb in placedLabels)
            {
                if (BoxesOverlap(centerBox, pb, 0.35, 0.30)) { blocked = true; break; }
            }
            if (!blocked)
            {
                foreach (var hg in allHoles)
                {
                    if (BoxOverlapsCircle(centerBox, hg.Cx, hg.Cy, hg.R + 0.4)) { blocked = true; break; }
                }
            }
            if (!blocked)
            {
                placedLabels.Add(centerBox);
                canvas.AddText(LayoutStyle.LayerAnnot, cg.Label, cg.Cx, cg.Cy,
                    LayoutStyle.AnchorCenterCenter, size: fontSize, bold: true,
                    color: LayoutStyle.ColorCutoutStroke, align: LayoutStyle.AlignCenter);
                return;
            }
        }

        var topCand = (Lx: cg.Cx, Ly: cg.Box.MinY - gap, Anchor: LayoutStyle.AnchorBottomCenter, Align: LayoutStyle.AlignCenter, Tier2: false);
        var botCand = (Lx: cg.Cx, Ly: cg.Box.MaxY + gap, Anchor: LayoutStyle.AnchorTopCenter, Align: LayoutStyle.AlignCenter, Tier2: false);
        var rightCand = (Lx: cg.Box.MaxX + gap, Ly: cg.Cy, Anchor: LayoutStyle.AnchorCenterLeft, Align: LayoutStyle.AlignLeft, Tier2: false);
        var leftCand = (Lx: cg.Box.MinX - gap, Ly: cg.Cy, Anchor: LayoutStyle.AnchorCenterRight, Align: LayoutStyle.AlignRight, Tier2: false);

        var diagCandidates = new (double Lx, double Ly, string Anchor, string Align, bool Tier2)[]
        {
            (cg.Box.MaxX + gap, cg.Box.MinY - gap, LayoutStyle.AnchorBottomLeft, LayoutStyle.AlignLeft, false),
            (cg.Box.MinX - gap, cg.Box.MinY - gap, LayoutStyle.AnchorBottomRight, LayoutStyle.AlignRight, false),
            (cg.Box.MaxX + gap, cg.Box.MaxY + gap, LayoutStyle.AnchorTopLeft, LayoutStyle.AlignLeft, false),
            (cg.Box.MinX - gap, cg.Box.MaxY + gap, LayoutStyle.AnchorTopRight, LayoutStyle.AlignRight, false),
            // Tier-2 staggered candidates with a thin leader line for closely packed slots
            (cg.Cx, cg.Box.MinY - 3.4, LayoutStyle.AnchorBottomCenter, LayoutStyle.AlignCenter, true),
            (cg.Cx, cg.Box.MaxY + 3.4, LayoutStyle.AnchorTopCenter, LayoutStyle.AlignCenter, true),
            (cg.Box.MaxX + 3.4, cg.Cy, LayoutStyle.AnchorCenterLeft, LayoutStyle.AlignLeft, true),
            (cg.Box.MinX - 3.4, cg.Cy, LayoutStyle.AnchorCenterRight, LayoutStyle.AlignRight, true),
            (cg.Cx + 3.8, cg.Box.MinY - 3.4, LayoutStyle.AnchorBottomCenter, LayoutStyle.AlignCenter, true),
            (cg.Cx - 3.8, cg.Box.MinY - 3.4, LayoutStyle.AnchorBottomCenter, LayoutStyle.AlignCenter, true),
            (cg.Cx + 3.8, cg.Box.MaxY + 3.4, LayoutStyle.AnchorTopCenter, LayoutStyle.AlignCenter, true),
            (cg.Cx - 3.8, cg.Box.MaxY + 3.4, LayoutStyle.AnchorTopCenter, LayoutStyle.AlignCenter, true)
        };

        var primaryOrder = cg.PreferDirection switch
        {
            CalloutDirection.Below => new[] { botCand, topCand, rightCand, leftCand },
            CalloutDirection.Right => new[] { rightCand, leftCand, topCand, botCand },
            CalloutDirection.Left => new[] { leftCand, rightCand, topCand, botCand },
            _ => new[] { topCand, botCand, rightCand, leftCand }
        };

        var candidates = new List<(double Lx, double Ly, string Anchor, string Align, bool Tier2)>(primaryOrder.Length + diagCandidates.Length);
        candidates.AddRange(primaryOrder);
        candidates.AddRange(diagCandidates);

        var bestIdx = 0;
        var bestScore = double.PositiveInfinity;
        var bestBox = default(CalloutBox);

        for (var idx = 0; idx < candidates.Count; idx++)
        {
            var c = candidates[idx];
            var box = EstimateCalloutBox(c.Lx, c.Ly, c.Anchor, labelW, labelH, pad);
            double score = idx + (c.Tier2 ? 25.0 : 0.0);

            foreach (var pb in placedLabels)
            {
                if (BoxesOverlap(box, pb, 0.45, 0.35))
                {
                    score += 1000.0;
                }
            }

            foreach (var hg in allHoles)
            {
                if (BoxOverlapsCircle(box, hg.Cx, hg.Cy, hg.R + 0.45))
                {
                    score += 500.0;
                }
            }

            foreach (var other in allCutouts)
            {
                if (other.Spec.Index == cg.Spec.Index) continue;
                var otherBox = new CalloutBox(other.Box.MinX, other.Box.MaxX, other.Box.MinY, other.Box.MaxY);
                if (BoxesOverlap(box, otherBox, 0.2, 0.2))
                {
                    score += 120.0;
                }
            }

            if (bounds is { } b)
            {
                if (box.X1 < b.MinX + 0.2 || box.X2 > b.MaxX - 0.2 ||
                    box.Y1 < b.MinY + 0.2 || box.Y2 > b.MaxY - 0.2)
                {
                    score += 180.0;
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

        if (chosen.Tier2)
        {
            var targetX = Math.Clamp(chosen.Lx, cg.Box.MinX, cg.Box.MaxX);
            var targetY = Math.Clamp(chosen.Ly, cg.Box.MinY, cg.Box.MaxY);
            canvas.AddLine(LayoutStyle.LayerAnnot, targetX, targetY, chosen.Lx, chosen.Ly,
                LayoutStyle.ColorCutoutStroke, 0.35);
        }

        canvas.AddText(LayoutStyle.LayerAnnot, cg.Label, chosen.Lx, chosen.Ly,
            chosen.Anchor, size: fontSize, bold: true, color: LayoutStyle.ColorCutoutStroke, align: chosen.Align);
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
        LayoutHoleSpec[] holes,
        LayoutCutoutShapeSpec[] cutouts)
    {
        var hasFeatures = holes.Length > 0 || cutouts.Length > 0;
        var bg = hasFeatures ? LayoutStyle.ColorStripDrilledBg : LayoutStyle.ColorWhite;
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
            bold: hasFeatures || code.Contains("[база]", StringComparison.Ordinal),
            color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);

        double XStrip(double uMm)
        {
            var uPhys = baseW == 4 ? spanMm - uMm : uMm;
            return sx + uPhys * scale;
        }
        double YStrip(double vMm)
        {
            var vPhys = baseT == 5 ? tMm - vMm : vMm;
            var vFrac = tMm > 0 ? vPhys / tMm : 0.5;
            return flipV ? sy + sh * (1.0 - vFrac) : sy + sh * vFrac;
        }

        var placed = new List<CalloutBox>();
        var cutoutGeoms = DrawStripCutoutsGeometry(canvas, cutouts, spanMm, tMm, sh, scale, XStrip, YStrip,
            preferDir: bandOnBottom ? CalloutDirection.Above : CalloutDirection.Below);

        var geoms = holes.Select(h =>
        {
            var cx = XStrip(h.UMm);
            var cy = YStrip(h.VMm);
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

        foreach (var cg in cutoutGeoms)
        {
            DrawCutoutCallout(canvas, cg, placed, geoms, cutoutGeoms, bounds: null);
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
        LayoutHoleSpec[] holes,
        LayoutCutoutShapeSpec[] cutouts)
    {
        var hasFeatures = holes.Length > 0 || cutouts.Length > 0;
        var bg = hasFeatures ? LayoutStyle.ColorStripDrilledBg : LayoutStyle.ColorWhite;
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
            bold: hasFeatures || code.Contains("[база]", StringComparison.Ordinal),
            color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);

        double XStrip(double vMm)
        {
            var vPhys = baseT == 5 ? tMm - vMm : vMm;
            var vFrac = tMm > 0 ? vPhys / tMm : 0.5;
            return flipV ? sx + sw * (1.0 - vFrac) : sx + sw * vFrac;
        }
        double YStrip(double uMm)
        {
            var yPhys = baseH == 2 ? spanMm - uMm : uMm;
            return sy + (spanMm - yPhys) * scale;
        }

        var placed = new List<CalloutBox>();
        var cutoutGeoms = DrawStripCutoutsGeometry(canvas, cutouts, spanMm, tMm, sw, scale,
            uToX: u => XStrip(0), // unused directly; vertical strip maps U->Y, V->X
            vToY: v => YStrip(0),
            preferDir: bandOnLeft ? CalloutDirection.Right : CalloutDirection.Left,
            verticalStrip: true,
            vertXOfV: XStrip,
            vertYOfU: YStrip);

        var geoms = holes.Select(h =>
        {
            var cx = XStrip(h.VMm);
            var cy = YStrip(h.UMm);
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

        foreach (var cg in cutoutGeoms)
        {
            DrawCutoutCallout(canvas, cg, placed, geoms, cutoutGeoms, bounds: null);
        }
    }

    private static CutoutGeom[] DrawStripCutoutsGeometry(
        LayoutPageCanvas canvas,
        LayoutCutoutShapeSpec[] cutouts,
        double uMax,
        double vMax,
        double stripThicknessPaper,
        double scale,
        Func<double, double> uToX,
        Func<double, double> vToY,
        CalloutDirection preferDir,
        bool verticalStrip = false,
        Func<double, double>? vertXOfV = null,
        Func<double, double>? vertYOfU = null)
    {
        if (cutouts.Length == 0) return [];

        double MapX(double u, double v) => verticalStrip ? vertXOfV!(v) : uToX(u);
        double MapY(double u, double v) => verticalStrip ? vertYOfU!(u) : vToY(v);

        var result = new List<CutoutGeom>(cutouts.Length);
        foreach (var c in cutouts)
        {
            switch (c.Kind)
            {
                case "rect":
                {
                    var u0 = c.UMm ?? 0;
                    var v0 = c.VMm ?? 0;
                    var wu = c.WidthUMm ?? 0;
                    var hv = c.HeightVMm ?? 0;
                    if (wu <= 0.1 || hv <= 0.1) continue;

                    var x1 = MapX(u0, v0);
                    var x2 = MapX(u0 + wu, v0 + hv);
                    var y1 = MapY(u0, v0);
                    var y2 = MapY(u0 + wu, v0 + hv);
                    var minX = Math.Min(x1, x2);
                    var minY = Math.Min(y1, y2);
                    var rw = Math.Max(Math.Abs(x2 - x1), 0.8);
                    var rh = Math.Max(Math.Abs(y2 - y1), 0.8);

                    canvas.AddRect(LayoutStyle.LayerDrilling, minX, minY, rw, rh,
                        LayoutStyle.ColorCutoutStroke, 0.85, LayoutStyle.ColorCutoutFill);

                    var box = new RectBounds(minX, minY, minX + rw, minY + rh);
                    result.Add(new CutoutGeom(c, $"В-{c.Index}", minX + rw / 2.0, minY + rh / 2.0, box, AllowInside: false, preferDir));
                    break;
                }
                case "circle":
                {
                    var cu = c.UMm ?? 0;
                    var cv = c.VMm ?? 0;
                    var r = c.RadiusMm ?? 0;
                    if (r <= 0.1) continue;

                    var cx = MapX(cu, cv);
                    var cy = MapY(cu, cv);
                    var rPaper = Math.Min(Math.Max(r * scale, 1.0), stripThicknessPaper * 0.42);
                    canvas.AddCircle(LayoutStyle.LayerDrilling, cx, cy, rPaper,
                        LayoutStyle.ColorCutoutStroke, 0.85, LayoutStyle.ColorCutoutFill);
                    canvas.DrawCrosshair(LayoutStyle.LayerDrilling, cx, cy, rPaper + 0.45, LayoutStyle.ColorCutoutStroke);

                    var box = new RectBounds(cx - rPaper, cy - rPaper, cx + rPaper, cy + rPaper);
                    result.Add(new CutoutGeom(c, $"В-{c.Index}", cx, cy, box, AllowInside: false, preferDir));
                    break;
                }
                case "fillet":
                {
                    var r = c.RadiusMm ?? 0;
                    if (r <= 0.1) continue;
                    var (cu, cv) = ResolveFilletCorner(c.Corner, uMax, vMax);
                    var cx = MapX(cu, cv);
                    var cy = MapY(cu, cv);
                    var rPaper = Math.Min(Math.Max(r * scale, 1.2), stripThicknessPaper * 0.45);
                    canvas.AddCircle(LayoutStyle.LayerDrilling, cx, cy, rPaper * 0.6,
                        LayoutStyle.ColorCutoutStroke, 0.8, LayoutStyle.ColorCutoutFill);
                    var box = new RectBounds(cx - rPaper, cy - rPaper, cx + rPaper, cy + rPaper);
                    result.Add(new CutoutGeom(c, $"В-{c.Index}", cx, cy, box, AllowInside: false, preferDir));
                    break;
                }
            }
        }

        return result.ToArray();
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
        IReadOnlyList<LayoutHoleSpec> holes,
        IReadOnlyList<LayoutCutoutShapeSpec> cutouts)
    {
        var uMarks = new Dictionary<double, TickSource>();
        var vMarks = new Dictionary<double, TickSource>();

        static void AddTick(Dictionary<double, TickSource> map, double val, TickSource src, double? minExclusive = null, double? maxExclusive = null)
        {
            var r = Math.Round(val, 2);
            if (minExclusive is { } lo && r <= lo + 0.05) return;
            if (maxExclusive is { } hi && r >= hi - 0.05) return;
            map[r] = map.TryGetValue(r, out var existing) ? existing | src : src;
        }

        foreach (var h in holes)
        {
            if (h.FaceNumber is 5 or 6)
            {
                AddTick(uMarks, h.UMm, TickSource.Hole);
                AddTick(vMarks, h.VMm, TickSource.Hole);
            }
            else if (h.FaceNumber is 1 or 2)
            {
                AddTick(uMarks, h.UMm, TickSource.Hole);
            }
            else if (h.FaceNumber is 3 or 4)
            {
                AddTick(vMarks, h.UMm, TickSource.Hole);
            }
        }

        foreach (var c in cutouts)
        {
            if (c.FaceNumber is 5 or 6)
            {
                switch (c.Kind)
                {
                    case "rect":
                        if (c.UMm is { } ru && c.WidthUMm is { } wu)
                        {
                            AddTick(uMarks, ru, TickSource.Cutout, 0, wMm);
                            AddTick(uMarks, ru + wu, TickSource.Cutout, 0, wMm);
                        }
                        if (c.VMm is { } rv && c.HeightVMm is { } hv)
                        {
                            AddTick(vMarks, rv, TickSource.Cutout, 0, hMm);
                            AddTick(vMarks, rv + hv, TickSource.Cutout, 0, hMm);
                        }
                        break;
                    case "circle":
                        if (c.UMm is { } cu) AddTick(uMarks, cu, TickSource.Cutout, 0, wMm);
                        if (c.VMm is { } cv) AddTick(vMarks, cv, TickSource.Cutout, 0, hMm);
                        break;
                    case "fillet":
                        if (c.RadiusMm is { } r && r > 0.1)
                        {
                            var uTan = c.Corner is "u1_v0" or "u1_v1" ? wMm - r : r;
                            var vTan = c.Corner is "u0_v1" or "u1_v1" ? hMm - r : r;
                            AddTick(uMarks, uTan, TickSource.Cutout, 0, wMm);
                            AddTick(vMarks, vTan, TickSource.Cutout, 0, hMm);
                        }
                        break;
                }
            }
            else if (c.FaceNumber is 1 or 2)
            {
                switch (c.Kind)
                {
                    case "rect":
                        if (c.UMm is { } ru && c.WidthUMm is { } wu)
                        {
                            AddTick(uMarks, ru, TickSource.Cutout, 0, wMm);
                            AddTick(uMarks, ru + wu, TickSource.Cutout, 0, wMm);
                        }
                        break;
                    case "circle":
                        if (c.UMm is { } cu) AddTick(uMarks, cu, TickSource.Cutout, 0, wMm);
                        break;
                    case "fillet":
                        if (c.RadiusMm is { } r && r > 0.1)
                        {
                            var uTan = c.Corner is "u1_v0" or "u1_v1" ? wMm - r : r;
                            AddTick(uMarks, uTan, TickSource.Cutout, 0, wMm);
                        }
                        break;
                }
            }
            else if (c.FaceNumber is 3 or 4)
            {
                switch (c.Kind)
                {
                    case "rect":
                        if (c.UMm is { } ru && c.WidthUMm is { } wu)
                        {
                            AddTick(vMarks, ru, TickSource.Cutout, 0, hMm);
                            AddTick(vMarks, ru + wu, TickSource.Cutout, 0, hMm);
                        }
                        break;
                    case "circle":
                        if (c.UMm is { } cu) AddTick(vMarks, cu, TickSource.Cutout, 0, hMm);
                        break;
                    case "fillet":
                        if (c.RadiusMm is { } r && r > 0.1)
                        {
                            var vTan = c.Corner is "u1_v0" or "u1_v1" ? hMm - r : r;
                            AddTick(vMarks, vTan, TickSource.Cutout, 0, hMm);
                        }
                        break;
                }
            }
        }

        var uEntries = uMarks
            .Select(kvp => (Tx: baseW == 4 ? px + (wMm - kvp.Key) * scale : px + kvp.Key * scale, Val: kvp.Key, Src: kvp.Value))
            .OrderBy(e => e.Tx);
        var lastX = double.NegativeInfinity;
        foreach (var (tx, u, src) in uEntries)
        {
            if (tx - lastX < 6.5) continue;
            var color = src == TickSource.Cutout ? LayoutStyle.ColorCutoutStroke : LayoutStyle.ColorDim;
            canvas.AddLine(LayoutStyle.LayerAnnot, tx, py, tx, py - 2.0, color, 0.4);
            canvas.AddText(LayoutStyle.LayerAnnot, LayoutStyle.FormatNum(u), tx, py - 2.3,
                LayoutStyle.AnchorBottomCenter, size: 5.4, color: color, align: LayoutStyle.AlignCenter);
            lastX = tx;
        }

        var vEntries = vMarks
            .Select(kvp => (Ty: baseH == 2 ? py + kvp.Key * scale : py + (hMm - kvp.Key) * scale, Val: kvp.Key, Src: kvp.Value))
            .OrderBy(e => e.Ty);
        var lastY = double.NegativeInfinity;
        foreach (var (ty, v, src) in vEntries)
        {
            if (ty - lastY < 5.0) continue;
            var color = src == TickSource.Cutout ? LayoutStyle.ColorCutoutStroke : LayoutStyle.ColorDim;
            canvas.AddLine(LayoutStyle.LayerAnnot, px + pw, ty, px + pw + 2.0, ty, color, 0.4);
            canvas.AddText(LayoutStyle.LayerAnnot, LayoutStyle.FormatNum(v), px + pw + 2.3, ty,
                LayoutStyle.AnchorCenterLeft, size: 5.4, color: color);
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
                if (BoxesOverlap(box, pb, 0.45, 0.40))
                {
                    score += 1000.0;
                }
            }

            foreach (var hg in allHoles)
            {
                if (BoxOverlapsCircle(box, hg.Cx, hg.Cy, hg.R + 0.45))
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

    private static bool BoxesOverlap(CalloutBox a, CalloutBox b, double marginX, double marginY) =>
        a.X1 < b.X2 + marginX && a.X2 > b.X1 - marginX &&
        a.Y1 < b.Y2 + marginY && a.Y2 > b.Y1 - marginY;

    private static bool BoxOverlapsCircle(CalloutBox box, double cx, double cy, double minClear)
    {
        var nearestX = Math.Clamp(cx, box.X1, box.X2);
        var nearestY = Math.Clamp(cy, box.Y1, box.Y2);
        var dx = cx - nearestX;
        var dy = cy - nearestY;
        return dx * dx + dy * dy < minClear * minClear;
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

    private static PanelInfoLayout BuildPanelInfoCardLayout(LayoutUniquePanelSpec panel, double scaleDenom, double w)
    {
        var usableW = Math.Max(w - 5.0, 20.0);
        var panelNamesRaw = string.Join(", ", panel.PanelNames.Select(n => n.Trim()).Where(n => n.Length > 0));
        var containersRaw = string.Join(", ", panel.ContainerNames.Select(n => n.Trim()).Where(n => n.Length > 0));
        if (containersRaw.Length == 0) containersRaw = "—";
        var scaleStr = Math.Abs(scaleDenom - Math.Round(scaleDenom)) < 0.001
            ? $"1:{(int)Math.Round(scaleDenom)}"
            : $"1:{LayoutStyle.FormatNum(scaleDenom)}";
        var baseStr = string.IsNullOrEmpty(panel.BaseSummary) ? "3·В1, 1·Ш1, 6·Низ" : panel.BaseSummary;
        var edgeRaw = string.IsNullOrEmpty(panel.EdgeSummary) ? "—" : panel.EdgeSummary;

        var entriesList = new List<(string Text, bool Bold, string Color, bool Wrap)>();
        if (panelNamesRaw.Length > 0)
        {
            entriesList.Add(($"Деталь: {panelNamesRaw}", true, LayoutStyle.ColorInk, true));
        }
        entriesList.Add(($"Контейнер: {containersRaw}", false, LayoutStyle.ColorInk, true));
        entriesList.Add(($"Готовый: {LayoutStyle.FormatNum(panel.WidthMm)} × {LayoutStyle.FormatNum(panel.HeightMm)} × {LayoutStyle.FormatNum(panel.ThicknessMm)} мм", false, LayoutStyle.ColorInk, false));
        entriesList.Add(($"Распил: {LayoutStyle.FormatNum(panel.CutWidthMm)} × {LayoutStyle.FormatNum(panel.CutHeightMm)} мм  |  Масштаб {scaleStr}", false, LayoutStyle.ColorInk, false));
        entriesList.Add(($"Кромка: {edgeRaw}", false, LayoutStyle.ColorInk, true));
        entriesList.Add(($"База (0,0): {baseStr}", false, LayoutStyle.ColorAxis, false));
        entriesList.Add(($"Отверстий: {panel.Holes.Count} шт.  |  Вырезов: {panel.Cutouts.Count} шт.  |  Деталей: {panel.Quantity} шт.", true, LayoutStyle.ColorInk, false));
        var entries = entriesList.ToArray();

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

    private static void DrawEmptyNotice(LayoutPageCanvas canvas, double x, double y, double w, string message)
    {
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 18.0, LayoutStyle.ColorGrid, 0.5, LayoutStyle.ColorPanelBg);
        canvas.AddText(LayoutStyle.LayerAnnot, message, x + w / 2.0, y + 9.0,
            LayoutStyle.AnchorCenterCenter, size: 8.0, color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);
    }

    private static double DrawHolesTable(
        LayoutPageCanvas canvas,
        LayoutHoleSpec[] holes,
        double x,
        double y,
        double w,
        double maxH,
        string? sectionTitle,
        string emptyMessage,
        string? footerNote)
    {
        if (holes.Length == 0)
        {
            if (string.IsNullOrEmpty(emptyMessage)) return 0.0;
            DrawEmptyNotice(canvas, x, y, w, emptyMessage);
            return 18.0;
        }

        var curY = y;
        var titleSpace = 0.0;
        if (!string.IsNullOrEmpty(sectionTitle))
        {
            canvas.AddText(LayoutStyle.LayerAnnot, sectionTitle, x, curY + 2.2,
                LayoutStyle.AnchorCenterLeft, size: 6.8, bold: true, color: LayoutStyle.ColorInk);
            curY += TableTitleHMm;
            titleSpace = TableTitleHMm;
        }

        string[] headers = ["№", "Грань", "U, мм", "V, мм", "Ø×Гл.", "Тип"];
        double[] baseWidths = [8.5, 16.5, 14.5, 14.5, 18.5, 19.5];
        var scaleW = w / baseWidths.Sum();
        var colWidths = baseWidths.Select(cw => cw * scaleW).ToArray();

        var hasFooter = !string.IsNullOrEmpty(footerNote);
        var footerSpace = hasFooter ? TableFooterHMm : 0.0;
        var rowH = Math.Min(TableMaxRowHMm, (maxH - titleSpace - TableHeaderHMm - footerSpace) / Math.Max(holes.Length, 1));
        var rowHeights = new double[holes.Length + 1];
        rowHeights[0] = TableHeaderHMm;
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

        var tableH = TableHeaderHMm + rowH * holes.Length;
        canvas.AddTable(LayoutStyle.LayerAnnot, x, curY, w, tableH, colWidths, rowHeights, cells);

        if (hasFooter)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, footerNote!,
                x + w, curY + tableH + 3.2, LayoutStyle.AnchorCenterRight, size: 6.3, bold: true,
                color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignRight);
        }

        return titleSpace + tableH + footerSpace;
    }

    private static double DrawCutoutsTable(
        LayoutPageCanvas canvas,
        LayoutUniquePanelSpec panel,
        LayoutCutoutShapeSpec[] cutouts,
        double x,
        double y,
        double w,
        double maxH,
        string? sectionTitle,
        string? footerNote)
    {
        if (cutouts.Length == 0) return 0.0;

        var curY = y;
        var titleSpace = 0.0;
        if (!string.IsNullOrEmpty(sectionTitle))
        {
            canvas.AddText(LayoutStyle.LayerAnnot, sectionTitle, x, curY + 2.2,
                LayoutStyle.AnchorCenterLeft, size: 6.8, bold: true, color: LayoutStyle.ColorCutoutStroke);
            curY += TableTitleHMm;
            titleSpace = TableTitleHMm;
        }

        string[] headers = ["№", "Грань", "U, мм", "V, мм", "Размер", "Тип"];
        double[] baseWidths = [9.0, 13.5, 17.5, 16.0, 18.5, 17.5];
        var scaleW = w / baseWidths.Sum();
        var colWidths = baseWidths.Select(cw => cw * scaleW).ToArray();

        var hasFooter = !string.IsNullOrEmpty(footerNote);
        var footerSpace = hasFooter ? TableFooterHMm : 0.0;
        var rowH = Math.Min(TableMaxRowHMm, (maxH - titleSpace - TableHeaderHMm - footerSpace) / Math.Max(cutouts.Length, 1));
        var rowHeights = new double[cutouts.Length + 1];
        rowHeights[0] = TableHeaderHMm;
        for (var i = 1; i < rowHeights.Length; i++) rowHeights[i] = rowH;

        var cells = new List<IReadOnlyList<LayoutRenderTableCell>>(cutouts.Length + 1);
        cells.Add(headers.Select(h => new LayoutRenderTableCell(h, 6.3, true, LayoutStyle.ColorInk, LayoutStyle.AlignCenter, LayoutStyle.ColorTableHeaderBg)).ToArray());

        var fontSize = w >= 150.0 ? 6.4 : 5.9;

        for (var idx = 0; idx < cutouts.Length; idx++)
        {
            var c = cutouts[idx];
            var bg = idx % 2 == 1 ? LayoutStyle.ColorPanelBg : LayoutStyle.ColorWhite;
            var (uStr, vStr, sizeStr, typeStr) = FormatCutoutRow(panel, c);
            var faceStr = $"{c.FaceNumber}:{c.FaceCode}";

            string[] vals =
            [
                $"В-{c.Index}",
                faceStr,
                uStr,
                vStr,
                sizeStr,
                typeStr
            ];

            var rowCells = new LayoutRenderTableCell[headers.Length];
            for (var ci = 0; ci < headers.Length; ci++)
            {
                var align = ci == 5 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
                var color = ci is 0 or 1 ? LayoutStyle.ColorCutoutStroke : LayoutStyle.ColorInk;
                rowCells[ci] = new LayoutRenderTableCell(vals[ci], fontSize, ci == 0, color, align, bg);
            }
            cells.Add(rowCells);
        }

        var tableH = TableHeaderHMm + rowH * cutouts.Length;
        canvas.AddTable(LayoutStyle.LayerAnnot, x, curY, w, tableH, colWidths, rowHeights, cells);

        if (hasFooter)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, footerNote!,
                x + w, curY + tableH + 3.2, LayoutStyle.AnchorCenterRight, size: 6.3, bold: true,
                color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignRight);
        }

        return titleSpace + tableH + footerSpace;
    }

    private static (string U, string V, string Size, string Type) FormatCutoutRow(
        LayoutUniquePanelSpec panel,
        LayoutCutoutShapeSpec c)
    {
        var (uMax, vMax, _) = PanelFaces.GetDimensions(panel.WidthMm, panel.HeightMm, panel.ThicknessMm, c.FaceNumber);

        switch (c.Kind)
        {
            case "rect":
            {
                var u0 = c.UMm ?? 0;
                var v0 = c.VMm ?? 0;
                var wu = c.WidthUMm ?? 0;
                var hv = c.HeightVMm ?? 0;
                var u1 = Math.Round(u0 + wu, 2);
                var v1 = Math.Round(v0 + hv, 2);

                var uStr = $"{LayoutStyle.FormatNum(u0)}–{LayoutStyle.FormatNum(u1)}";
                var vStr = $"{LayoutStyle.FormatNum(v0)}–{LayoutStyle.FormatNum(v1)}";
                var sizeStr = c.CornerRadiusMm is { } cr && cr > 0.05
                    ? $"{LayoutStyle.FormatNum(wu)}×{LayoutStyle.FormatNum(hv)} r{LayoutStyle.FormatNum(cr)}"
                    : $"{LayoutStyle.FormatNum(wu)}×{LayoutStyle.FormatNum(hv)}";

                var touchesU = u0 <= 0.05 || u1 >= uMax - 0.05;
                var touchesV = v0 <= 0.05 || v1 >= vMax - 0.05;
                var typeStr = touchesU && touchesV
                    ? "Угл. выпил"
                    : touchesU || touchesV
                        ? "Выпил"
                        : "Внутр. паз";

                return (uStr, vStr, sizeStr, typeStr);
            }
            case "circle":
            {
                var cu = c.UMm ?? 0;
                var cv = c.VMm ?? 0;
                var r = c.RadiusMm ?? 0;
                return (
                    LayoutStyle.FormatNum(cu),
                    LayoutStyle.FormatNum(cv),
                    $"Ø{LayoutStyle.FormatNum(r * 2.0)} (R{LayoutStyle.FormatNum(r)})",
                    "Круг (ц.)");
            }
            case "fillet":
            {
                var r = c.RadiusMm ?? 0;
                var (cu, cv) = ResolveFilletCorner(c.Corner, uMax, vMax);
                var cornerCode = FormatFilletCornerLabel(panel, c.FaceNumber, c.Corner);
                return (
                    LayoutStyle.FormatNum(cu),
                    LayoutStyle.FormatNum(cv),
                    $"R{LayoutStyle.FormatNum(r)}",
                    $"Скр. {cornerCode}");
            }
            default:
                return (
                    c.UMm is { } u ? LayoutStyle.FormatNum(u) : "—",
                    c.VMm is { } v ? LayoutStyle.FormatNum(v) : "—",
                    "—",
                    c.Kind);
        }
    }

    private static (double U, double V) ResolveFilletCorner(string? corner, double uMax, double vMax) =>
        corner switch
        {
            "u1_v0" => (uMax, 0.0),
            "u0_v1" => (0.0, vMax),
            "u1_v1" => (uMax, vMax),
            _ => (0.0, 0.0)
        };

    private static string FormatFilletCornerLabel(LayoutUniquePanelSpec panel, int faceNumber, string? corner)
    {
        var (uBaseFace, vBaseFace) = faceNumber switch
        {
            1 or 2 => (panel.BaseWFace, panel.BaseTFace),
            3 or 4 => (panel.BaseHFace, panel.BaseTFace),
            _ => (panel.BaseWFace, panel.BaseHFace)
        };

        var uFace = corner is "u1_v0" or "u1_v1" ? PanelFaces.GetOppositeFace(uBaseFace) : uBaseFace;
        var vFace = corner is "u0_v1" or "u1_v1" ? PanelFaces.GetOppositeFace(vBaseFace) : vBaseFace;
        return $"{PanelFaces.Get(uFace).Code}/{PanelFaces.Get(vFace).Code}";
    }

    private static int FitTableRows(double availH, int cap, bool hasTitle, bool hasFooter)
    {
        var overhead = TableHeaderHMm + (hasTitle ? TableTitleHMm : 0.0) + (hasFooter ? TableFooterHMm : 0.0);
        var rows = (int)Math.Floor((availH - overhead) / TableMinRowHMm);
        return Math.Clamp(rows, 0, cap);
    }

    private static double MinTableHeight(int rowCount, bool hasTitle, bool hasFooter) =>
        TableHeaderHMm + (hasTitle ? TableTitleHMm : 0.0) + (hasFooter ? TableFooterHMm : 0.0) + rowCount * TableMinRowHMm;

    private static double PreferredTableHeight(int rowCount, bool hasTitle, bool hasFooter) =>
        TableHeaderHMm + (hasTitle ? TableTitleHMm : 0.0) + (hasFooter ? TableFooterHMm : 0.0) + rowCount * TableMaxRowHMm;

    private static int CeilDiv(int count, int pageSize) =>
        count <= 0 ? 0 : (int)Math.Ceiling(count / (double)pageSize);

    [Flags]
    private enum TickSource
    {
        None = 0,
        Hole = 1,
        Cutout = 2
    }

    private enum CalloutDirection
    {
        Above,
        Below,
        Left,
        Right
    }

    private sealed record PanelTablesPlan(
        int FirstPageHoles,
        int FirstPageCutouts,
        bool ShowHolesTitle,
        bool ShowCutoutsTitle,
        int HolesContPages,
        int CutoutsContPages)
    {
        public int TotalPageCount => 1 + HolesContPages + CutoutsContPages;
    }

    private sealed record HoleGeom(LayoutHoleSpec Hole, double Cx, double Cy, double Dia, double R);
    private sealed record CutoutGeom(
        LayoutCutoutShapeSpec Spec,
        string Label,
        double Cx,
        double Cy,
        RectBounds Box,
        bool AllowInside,
        CalloutDirection PreferDirection);
    private readonly record struct CalloutBox(double X1, double X2, double Y1, double Y2);
    private readonly record struct RectBounds(double MinX, double MinY, double MaxX, double MaxY);
    private sealed record PanelInfoLine(string Text, double RelY, bool Bold, string Color);
    private sealed record PanelInfoLayout(List<PanelInfoLine> Lines, double Height);
}
