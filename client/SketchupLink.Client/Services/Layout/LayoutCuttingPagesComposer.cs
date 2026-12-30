namespace SketchupLink.Client.Services.Layout;

/// <summary>
/// Composes the cutting workshop pages:
/// - Cutting &amp; edge-banding schedule pages (Раскрой — задание)
/// - Graphic guillotine sheet cutting maps (Карта №N) with strip rulers, kerf cuts, edge bands, and offcuts.
/// </summary>
internal sealed class LayoutCuttingPagesComposer
{
    private static readonly string[] SchedHeaders =
        ["Поз.", "Контейнер", "Т, мм", "Распил (Ш×В), мм", "Готовый, мм", "Ш1", "Ш2", "В1", "В2", "Кол-во", "Карта", "Примечание"];
    private static readonly double[] SchedWidths =
        [13.0, 50.0, 12.0, 32.0, 28.0, 14.0, 14.0, 14.0, 14.0, 15.0, 19.0, 46.0];
    private const double SchedHeaderHMm = 7.4;
    private const double SchedMinRowHMm = 6.4;
    private const double SchedRowPadMm = 2.8;
    private const double SchedRowLineHMm = 3.5;
    private const double SchedFontSize = 6.6;
    private const double SchedCellHPadMm = 3.6;
    private const double SchedTableWMm = 271.0;
    private const double SchedMaxHMm = 172.0;
    private const double SchedGapMm = 4.0;

    private const double MapZoneXMm = 13.0;
    private const double MapZoneYMm = 25.0;
    private const double MapZoneWMm = 191.0;
    private const double MapZoneHMm = 172.0;
    private const double MapRightXMm = 208.0;
    private const double MapRightWMm = 76.0;

    private readonly LayoutDrawingSpec _spec;
    private readonly LayoutCuttingPlanSpec? _plan;
    private readonly List<SchedulePagePlan> _schedulePages;

    public LayoutCuttingPagesComposer(LayoutDrawingSpec spec)
    {
        _spec = spec;
        _plan = spec.CuttingPlan;
        _schedulePages = BuildSchedulePagesPlan();
    }

    public int TotalPageCount => _schedulePages.Count + (_plan?.Sheets.Count ?? 0);

    public int BuildPages(List<LayoutRenderPage> pages, int startPageNum, int totalPages)
    {
        if (_plan is null) return startPageNum;
        var pageNum = BuildSchedulePages(pages, startPageNum, totalPages);
        pageNum = BuildMapPages(pages, pageNum, totalPages);
        return pageNum;
    }

    // --- Cutting Schedule Pages ------------------------------------------------

    private List<SchedulePagePlan> BuildSchedulePagesPlan()
    {
        if (_plan is null) return [];
        if (_plan.ScheduleRows.Count == 0 && _plan.Sheets.Count == 0) return [];

        var paramsLayout = BuildParamsCardLayout(SchedTableWMm);
        var footerLayout = BuildFooterCardLayout(SchedTableWMm);
        var rows = _plan.ScheduleRows.Select(PrepareScheduleRow).ToList();

        var firstAvailH = SchedMaxHMm - paramsLayout.Height - SchedGapMm - SchedHeaderHMm;
        var contAvailH = SchedMaxHMm - SchedHeaderHMm;

        var result = new List<SchedulePagePlan>();
        var currentRows = new List<ScheduleRowData>();
        var usedH = 0.0;
        var isFirst = true;

        foreach (var row in rows)
        {
            var availH = isFirst ? firstAvailH : contAvailH;
            if (currentRows.Count > 0 && usedH + row.Height > availH)
            {
                result.Add(new SchedulePagePlan(isFirst ? paramsLayout : null, currentRows, null));
                currentRows = [];
                usedH = 0.0;
                isFirst = false;
            }

            availH = isFirst ? firstAvailH : contAvailH;
            var clamped = row with { Height = Math.Min(row.Height, Math.Max(availH, 10.0)) };
            currentRows.Add(clamped);
            usedH += clamped.Height;
        }

        var finalAvail = isFirst ? firstAvailH : contAvailH;
        if (usedH + SchedGapMm + footerLayout.Height <= finalAvail)
        {
            result.Add(new SchedulePagePlan(isFirst ? paramsLayout : null, currentRows, footerLayout));
        }
        else
        {
            result.Add(new SchedulePagePlan(isFirst ? paramsLayout : null, currentRows, null));
            result.Add(new SchedulePagePlan(null, [], footerLayout));
        }

        return result;
    }

    private ParamsCardLayout BuildParamsCardLayout(double cardW)
    {
        var plan = _plan!;
        var opts = plan.Options;
        var rotStr = opts.AllowRotation ? "разрешён (90°, отметка ↻)" : "запрещён (по текстуре)";

        var rawLines = new List<(string Text, bool Bold)>
        {
            ($"Формат листа: {LayoutStyle.FormatNum(opts.SheetLengthMm)} × {LayoutStyle.FormatNum(opts.SheetWidthMm)} мм  |  Полезная зона: {LayoutStyle.FormatNum(plan.UsableLengthMm)} × {LayoutStyle.FormatNum(plan.UsableWidthMm)} мм  |  Опиловка: {LayoutStyle.FormatNum(opts.TrimMm)} мм  |  Пропил (керф): {LayoutStyle.FormatNum(opts.KerfMm)} мм  |  Поворот: {rotStr}", false),
            ($"Итого по раскрою: {plan.TotalSheetCount} {LayoutStyle.PluralRu(plan.TotalSheetCount, "лист", "листа", "листов")} (карт: {plan.TotalMapCount})  |  Деталей: {plan.TotalPlacedPartCount} шт.  |  Средний КИМ: {LayoutStyle.FormatNum(plan.AverageUtilizationPercent)}%  |  Суммарный рез: {LayoutStyle.FormatNum(plan.TotalCutLengthMeters)} п.м.", true)
        };

        if (plan.ThicknessSummaries.Count > 0)
        {
            var parts = plan.ThicknessSummaries.Select(ts =>
                $"{LayoutStyle.FormatNum(ts.ThicknessMm)} мм — {ts.SheetCount} {LayoutStyle.PluralRu(ts.SheetCount, "лист", "листа", "листов")} (КИМ {LayoutStyle.FormatNum(ts.UtilizationPercent)}%, {ts.PartCount} дет., рез {LayoutStyle.FormatNum(ts.CutLengthMeters)} п.м.)");
            rawLines.Add(($"По толщинам: {string.Join("; ", parts)}", false));
        }

        var usableW = Math.Max(cardW - 6.0, 40.0);
        var displayLines = new List<CardLine>();
        var relY = 9.5;
        for (var idx = 0; idx < rawLines.Count; idx++)
        {
            if (idx > 0) relY += 4.3;
            var wrapped = LayoutStyle.WrapText(rawLines[idx].Text, usableW, 6.8).Split('\n');
            for (var lIdx = 0; lIdx < wrapped.Length; lIdx++)
            {
                if (lIdx > 0) relY += 3.5;
                displayLines.Add(new CardLine(wrapped[lIdx], relY, 0.0, rawLines[idx].Bold, false));
            }
        }

        var height = Math.Max(19.0, relY + 3.2);
        return new ParamsCardLayout(displayLines, height);
    }

    private FooterCardLayout BuildFooterCardLayout(double cardW)
    {
        var plan = _plan!;
        var usableW = Math.Max(cardW - 6.0, 40.0);
        string[] notes =
        [
            "Размеры в столбце «Распил (Ш×В)» указаны в чистовом пильном размере заготовки (за вычетом толщины кромки ПВХ по соответствующим торцам).",
            "Стороны кромления: Ш1 — нижний торец (вдоль Ш), Ш2 — верхний торец (вдоль Ш), В1 — левый торец (вдоль В), В2 — правый торец (вдоль В).",
            "На картах раскроя: красная штриховая линия — 1-й сквозной рез (роспуск листа на полосы), синяя — 2-й/3-й рез; «↻» — деталь повёрнута на 90°."
        ];

        var unplacedLines = plan.UnplacedPanels
            .Select(u => $"ВНИМАНИЕ — не поместилась на лист: {u.Code} ({LayoutStyle.FormatNum(u.CutWidthMm)}×{LayoutStyle.FormatNum(u.CutHeightMm)}×{LayoutStyle.FormatNum(u.ThicknessMm)} мм, {u.Quantity} шт.) — {u.Reason}.")
            .ToList();

        var displayLines = new List<CardLine>();
        var relY = 9.5;

        for (var idx = 0; idx < unplacedLines.Count; idx++)
        {
            if (idx > 0) relY += 4.3;
            var wrapped = LayoutStyle.WrapText($"! {unplacedLines[idx]}", usableW, 6.8).Split('\n');
            for (var lIdx = 0; lIdx < wrapped.Length; lIdx++)
            {
                if (lIdx > 0) relY += 3.5;
                displayLines.Add(new CardLine(wrapped[lIdx], relY, lIdx > 0 ? 2.5 : 0.0, true, true));
            }
        }

        for (var idx = 0; idx < notes.Length; idx++)
        {
            if (idx > 0 || unplacedLines.Count > 0) relY += 4.3;
            var wrapped = LayoutStyle.WrapText($"• {notes[idx]}", usableW, 6.8).Split('\n');
            for (var lIdx = 0; lIdx < wrapped.Length; lIdx++)
            {
                if (lIdx > 0) relY += 3.5;
                displayLines.Add(new CardLine(wrapped[lIdx], relY, lIdx > 0 ? 2.5 : 0.0, false, false));
            }
        }

        var height = Math.Max(19.0, relY + 3.2);
        return new FooterCardLayout(displayLines, height, unplacedLines.Count > 0);
    }

    private static ScheduleRowData PrepareScheduleRow(LayoutCuttingScheduleRowSpec row)
    {
        var contW = Math.Max(SchedWidths[1] - SchedCellHPadMm, 8.0);
        var noteW = Math.Max(SchedWidths[11] - SchedCellHPadMm, 8.0);

        var containers = LayoutStyle.FormatContainerNamesMultiline(row.ContainerNames, contW, SchedFontSize);
        var tStr = LayoutStyle.FormatNum(row.ThicknessMm);
        var cutStr = $"{LayoutStyle.FormatNum(row.CutWidthMm)} × {LayoutStyle.FormatNum(row.CutHeightMm)}";
        var finStr = $"{LayoutStyle.FormatNum(row.WidthMm)} × {LayoutStyle.FormatNum(row.HeightMm)}";

        double?[] edgeVals = [row.Edge1Mm, row.Edge2Mm, row.Edge3Mm, row.Edge4Mm];
        var edgeStrs = edgeVals.Select(v => v is { } e && e > 0 ? LayoutStyle.FormatNum(e) : "—").ToArray();
        var qtyStr = $"{row.Quantity} шт.";
        var mapsStr = string.IsNullOrEmpty(row.MapNumbersLabel) ? "—" : row.MapNumbersLabel;

        var noteParts = new List<string>(2);
        if (row.HoleCount > 0) noteParts.Add($"присадка ({row.HoleCount} отв.)");
        if (row.CutoutCount > 0) noteParts.Add($"вырезы ({row.CutoutCount})");
        var noteRaw = noteParts.Count == 0 ? "только распил" : string.Join(", ", noteParts);
        var noteStr = LayoutStyle.WrapText(noteRaw, noteW, SchedFontSize);

        string[] values =
        [
            row.Code, containers, tStr, cutStr, finStr,
            edgeStrs[0], edgeStrs[1], edgeStrs[2], edgeStrs[3],
            qtyStr, mapsStr, noteStr
        ];
        var maxLines = values.Max(LayoutStyle.LineCount);
        var rowH = Math.Max(SchedMinRowHMm, SchedRowPadMm + maxLines * SchedRowLineHMm);

        return new ScheduleRowData(values, edgeVals, rowH);
    }

    private int BuildSchedulePages(List<LayoutRenderPage> pages, int startPageNum, int totalPages)
    {
        if (_schedulePages.Count == 0) return startPageNum;
        var pageNum = startPageNum;
        var totalSheets = _plan!.TotalSheetCount;
        var badge = totalSheets > 0 ? $"Листов: {totalSheets} шт." : null;

        for (var idx = 0; idx < _schedulePages.Count; idx++)
        {
            var p = _schedulePages[idx];
            var tabName = idx == 0 ? "Раскрой — задание" : $"Раскрой — задание ({idx + 1})";
            var canvas = new LayoutPageCanvas(tabName);
            var title = idx == 0
                ? $"{_spec.DrawingName} — Задание на раскрой и кромление (в цех)"
                : $"{_spec.DrawingName} — Задание на раскрой и кромление (продолж.)";

            canvas.DrawPageFrame(title, _spec.GeneratedAtIso, pageNum, totalPages, badge);

            var curY = 25.0;
            if (p.ParamsLayout is not null)
            {
                DrawParamsCard(canvas, p.ParamsLayout, 13.0, curY, SchedTableWMm);
                curY += p.ParamsLayout.Height + SchedGapMm;
            }
            if (p.Rows.Count > 0)
            {
                var tableH = DrawScheduleTable(canvas, p.Rows, 13.0, curY);
                curY += tableH + SchedGapMm;
            }
            if (p.FooterLayout is not null)
            {
                DrawFooterCard(canvas, p.FooterLayout, 13.0, curY, SchedTableWMm);
            }

            pages.Add(canvas.Build());
            pageNum++;
        }

        return pageNum;
    }

    private static void DrawParamsCard(LayoutPageCanvas canvas, ParamsCardLayout layout, double x, double y, double w)
    {
        var h = layout.Height;
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, h, LayoutStyle.ColorBorder, 0.6, LayoutStyle.ColorPanelBg);
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 6.2, LayoutStyle.ColorBorder, 0.5, LayoutStyle.ColorHeaderBg);
        canvas.AddText(LayoutStyle.LayerAnnot, "Параметры раскроя для станка и сводка по листам",
            x + 3.0, y + 3.1, LayoutStyle.AnchorCenterLeft, size: 7.4, bold: true, color: LayoutStyle.ColorInk);

        foreach (var line in layout.Lines)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, line.Text, x + 3.0, y + line.RelY,
                LayoutStyle.AnchorCenterLeft, size: 6.8, bold: line.Bold, color: LayoutStyle.ColorInk);
        }
    }

    private static double DrawScheduleTable(LayoutPageCanvas canvas, List<ScheduleRowData> rows, double x, double y)
    {
        var rowHeights = new List<double>(rows.Count + 1) { SchedHeaderHMm };
        var cells = new List<IReadOnlyList<LayoutRenderTableCell>>(rows.Count + 1);

        var headerRow = new LayoutRenderTableCell[SchedHeaders.Length];
        for (var ci = 0; ci < SchedHeaders.Length; ci++)
        {
            var align = ci is 1 or 11 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
            headerRow[ci] = new LayoutRenderTableCell(SchedHeaders[ci], 6.7, true, LayoutStyle.ColorInk, align, LayoutStyle.ColorTableHeaderBg);
        }
        cells.Add(headerRow);

        for (var idx = 0; idx < rows.Count; idx++)
        {
            var row = rows[idx];
            rowHeights.Add(row.Height);
            var baseBg = idx % 2 == 1 ? LayoutStyle.ColorPanelBg : LayoutStyle.ColorWhite;
            var dataRow = new LayoutRenderTableCell[SchedHeaders.Length];
            for (var ci = 0; ci < SchedHeaders.Length; ci++)
            {
                var align = ci is 1 or 11 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
                var isEdgeCol = ci is >= 5 and <= 8;
                var edgeVal = isEdgeCol ? row.EdgeVals[ci - 5] : null;
                var hasEdge = edgeVal is { } ev && ev > 0;

                var bg = hasEdge ? LayoutStyle.EdgeCellBgColor(edgeVal!.Value) : baseBg;
                var bold = ci is 0 or 3 or 9 || hasEdge;
                var color = ci is 4 or 11
                    ? LayoutStyle.ColorMuted
                    : isEdgeCol && !hasEdge
                        ? LayoutStyle.ColorBorder
                        : LayoutStyle.ColorInk;
                dataRow[ci] = new LayoutRenderTableCell(row.Values[ci], SchedFontSize, bold, color, align, bg);
            }
            cells.Add(dataRow);
        }

        var totalH = rowHeights.Sum();
        canvas.AddTable(LayoutStyle.LayerAnnot, x, y, SchedTableWMm, totalH, SchedWidths, rowHeights, cells);
        return totalH;
    }

    private static void DrawFooterCard(LayoutPageCanvas canvas, FooterCardLayout layout, double x, double y, double w)
    {
        var h = layout.Height;
        var stroke = layout.HasWarnings ? LayoutStyle.ColorWarnStroke : LayoutStyle.ColorBorder;
        var bg = layout.HasWarnings ? LayoutStyle.ColorWarnBg : LayoutStyle.ColorPanelBg;
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, h, stroke, 0.6, bg);
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 6.2, stroke, 0.5, LayoutStyle.ColorHeaderBg);
        var headerLbl = layout.HasWarnings
            ? "Примечания для цеха раскроя (есть предупреждения!)"
            : "Примечания для цеха раскроя и кромления";
        canvas.AddText(LayoutStyle.LayerAnnot, headerLbl, x + 3.0, y + 3.1,
            LayoutStyle.AnchorCenterLeft, size: 7.2, bold: true,
            color: layout.HasWarnings ? LayoutStyle.ColorWarnStroke : LayoutStyle.ColorInk);

        foreach (var line in layout.Lines)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, line.Text, x + 3.0 + line.Indent, y + line.RelY,
                LayoutStyle.AnchorCenterLeft, size: 6.8, bold: line.Bold,
                color: line.IsWarn ? LayoutStyle.ColorWarnStroke : LayoutStyle.ColorInk);
        }
    }

    // --- Graphic Sheet Cutting Maps --------------------------------------------

    private int BuildMapPages(List<LayoutRenderPage> pages, int startPageNum, int totalPages)
    {
        var plan = _plan!;
        if (plan.Sheets.Count == 0) return startPageNum;

        var opts = plan.Options;
        var pageNum = startPageNum;

        foreach (var sheet in plan.Sheets)
        {
            var qty = Math.Max(sheet.Quantity, 1);
            var tabSuffix = qty > 1 ? $" ×{qty}" : string.Empty;
            var canvas = new LayoutPageCanvas($"Карта №{sheet.MapNumber} ({LayoutStyle.FormatNum(sheet.ThicknessMm)} мм){tabSuffix}");

            var title = $"Карта раскроя №{sheet.MapNumber}  ·  Плита {LayoutStyle.FormatNum(sheet.ThicknessMm)} мм  ·  Лист {LayoutStyle.FormatNum(opts.SheetLengthMm)} × {LayoutStyle.FormatNum(opts.SheetWidthMm)} мм  (пропил {LayoutStyle.FormatNum(opts.KerfMm)}, опиловка {LayoutStyle.FormatNum(opts.TrimMm)})";
            var badge = qty > 1 ? $"Листов: {qty} шт." : $"Лист {sheet.SheetRangeLabel}";
            canvas.DrawPageFrame(title, _spec.GeneratedAtIso, pageNum, totalPages, badge);

            DrawSheetDiagram(canvas, sheet, opts.SheetLengthMm, opts.SheetWidthMm,
                plan.UsableLengthMm, plan.UsableWidthMm, opts.TrimMm);

            var cardH = DrawSheetInfoCard(canvas, sheet, opts.SheetLengthMm, opts.SheetWidthMm,
                plan.UsableLengthMm, plan.UsableWidthMm, opts.KerfMm, opts.TrimMm,
                MapRightXMm, MapZoneYMm, MapRightWMm);

            var tableY = MapZoneYMm + cardH + 3.0;
            var tableMaxH = Math.Max(MapZoneYMm + MapZoneHMm - tableY, 20.0);
            DrawSheetPartsTable(canvas, sheet.PanelRows, MapRightXMm, tableY, MapRightWMm, tableMaxH);

            pages.Add(canvas.Build());
            pageNum++;
        }

        return pageNum;
    }

    private static void DrawSheetDiagram(
        LayoutPageCanvas canvas,
        LayoutCuttingSheetSpec sheet,
        double sheetL,
        double sheetW,
        double usableL,
        double usableW,
        double trim)
    {
        const double zx = MapZoneXMm;
        const double zy = MapZoneYMm;
        const double zw = MapZoneWMm;
        const double zh = MapZoneHMm;

        canvas.AddRect(LayoutStyle.LayerDrawing, zx, zy, zw, zh, LayoutStyle.ColorGrid, 0.4, LayoutStyle.ColorWhite);

        var horizontal = !string.Equals(sheet.PrimaryCut, "vertical", StringComparison.OrdinalIgnoreCase);
        const double leftPad = 15.5;
        var rightPad = horizontal ? 18.5 : 8.0;
        var topPad = horizontal ? 11.0 : 18.5;
        const double bottomPad = 21.0;

        var availW = zw - leftPad - rightPad;
        var availH = zh - topPad - bottomPad;
        var scale = Math.Min(availW / Math.Max(sheetL, 1.0), availH / Math.Max(sheetW, 1.0));
        var scaleDenom = Math.Round(1.0 / Math.Max(scale, 0.0001), 1);

        var sw = sheetL * scale;
        var sh = sheetW * scale;
        var sx = zx + leftPad + (availW - sw) / 2.0;
        var sy = zy + topPad + (availH - sh) / 2.0;

        var schemeLabel = horizontal ? "1-й рез: продольные полосы (вдоль X)" : "1-й рез: поперечные полосы (вдоль Y)";
        canvas.AddText(LayoutStyle.LayerAnnot, schemeLabel, zx + 3.0, zy + 3.8,
            LayoutStyle.AnchorCenterLeft, size: 7.0, bold: true, color: LayoutStyle.ColorMuted);
        canvas.AddText(LayoutStyle.LayerAnnot,
            $"Масштаб ~1:{LayoutStyle.FormatNum(scaleDenom)}  ·  КИМ {LayoutStyle.FormatNum(sheet.UtilizationPercent)}%",
            zx + zw - 3.0, zy + 3.8, LayoutStyle.AnchorCenterRight, size: 7.0, bold: true,
            color: LayoutStyle.ColorInk, align: LayoutStyle.AlignRight);

        double PxOf(double xMm) => sx + xMm * scale;
        double PyOf(double yMm) => sy + (sheetW - yMm) * scale;

        // 1. Full sheet exterior
        canvas.AddRect(LayoutStyle.LayerDrawing, sx, sy, sw, sh,
            LayoutStyle.ColorInk, 0.85, trim > 0 ? LayoutStyle.ColorTrimBg : LayoutStyle.ColorSheetBg);

        // 2. Usable area inside perimeter trim
        if (trim > 0)
        {
            canvas.AddRect(LayoutStyle.LayerDrawing, PxOf(trim), PyOf(sheetW - trim),
                usableL * scale, usableW * scale,
                LayoutStyle.ColorBorder, 0.45, LayoutStyle.ColorSheetBg, LayoutStyle.PatternDash);
        }

        // 3. Offcuts
        foreach (var off in sheet.Offcuts)
        {
            if (off.WidthMm <= 0.1 || off.HeightMm <= 0.1) continue;
            var rx = PxOf(off.XMm);
            var ry = PyOf(off.YMm + off.HeightMm);
            var rw = off.WidthMm * scale;
            var rh = off.HeightMm * scale;

            canvas.AddRect(LayoutStyle.LayerDrawing, rx, ry, rw, rh, LayoutStyle.ColorBorder, 0.35, LayoutStyle.ColorOffcutFill);
            canvas.AddLine(LayoutStyle.LayerDrawing, rx, ry + rh, rx + rw, ry, LayoutStyle.ColorOffcutHatch, 0.3);

            if (off.IsUsable && rw >= 10.5 && rh >= 5.2)
            {
                var label = rh >= 9.0
                    ? $"Ост.\n{LayoutStyle.FormatNum(off.WidthMm)}×{LayoutStyle.FormatNum(off.HeightMm)}"
                    : rw >= 18.0
                        ? $"Ост. {LayoutStyle.FormatNum(off.WidthMm)}×{LayoutStyle.FormatNum(off.HeightMm)}"
                        : $"{LayoutStyle.FormatNum(off.WidthMm)}×{LayoutStyle.FormatNum(off.HeightMm)}";
                var fSize = rw >= 18.0 && rh >= 10.0 ? 5.6 : 4.8;
                canvas.AddText(LayoutStyle.LayerAnnot, label, rx + rw / 2.0, ry + rh / 2.0,
                    LayoutStyle.AnchorCenterCenter, size: fSize, bold: false,
                    color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);
            }
        }

        // 4. Placed parts + edge banding + labels
        foreach (var pl in sheet.Placements)
        {
            var rx = PxOf(pl.XMm);
            var ry = PyOf(pl.YMm + pl.PlacedHeightMm);
            var rw = pl.PlacedWidthMm * scale;
            var rh = pl.PlacedHeightMm * scale;

            canvas.AddRect(LayoutStyle.LayerDrawing, rx, ry, rw, rh, LayoutStyle.ColorInk, 0.7, LayoutStyle.ColorWhite);

            var inset = Math.Min(0.5, Math.Min(rw * 0.12, rh * 0.12));
            DrawCuttingPartEdge(canvas, pl.EdgeBottomMm, rx + inset, ry + rh - inset, rx + rw - inset, ry + rh - inset);
            DrawCuttingPartEdge(canvas, pl.EdgeTopMm, rx + inset, ry + inset, rx + rw - inset, ry + inset);
            DrawCuttingPartEdge(canvas, pl.EdgeLeftMm, rx + inset, ry + inset, rx + inset, ry + rh - inset);
            DrawCuttingPartEdge(canvas, pl.EdgeRightMm, rx + rw - inset, ry + inset, rx + rw - inset, ry + rh - inset);

            DrawCuttingPartLabel(canvas, pl, rx, ry, rw, rh);
        }

        // 5. Guillotine cut lines
        foreach (var cut in sheet.Cuts)
        {
            if (cut.Stage == 0) continue;

            var x1 = PxOf(cut.X1Mm);
            var y1 = PyOf(cut.Y1Mm);
            var x2 = PxOf(cut.X2Mm);
            var y2 = PyOf(cut.Y2Mm);

            if (cut.Stage == 1)
            {
                if (string.Equals(cut.Orientation, "horizontal", StringComparison.OrdinalIgnoreCase))
                {
                    x1 = sx - 1.2;
                    x2 = sx + sw + 1.2;
                }
                else
                {
                    y1 = sy - 1.2;
                    y2 = sy + sh + 1.2;
                }
                canvas.AddLine(LayoutStyle.LayerDrilling, x1, y1, x2, y2,
                    LayoutStyle.ColorCutPrimary, 0.7, LayoutStyle.PatternDash);
            }
            else
            {
                canvas.AddLine(LayoutStyle.LayerDrilling, x1, y1, x2, y2,
                    LayoutStyle.ColorCutSecondary, 0.45, LayoutStyle.PatternSolid);
            }
        }

        // 6. Strip dimensions ruler
        DrawStripDimensionsRuler(canvas, sheet.StripDimensions, horizontal, sx, sy, sw, sh, sheetW, scale);

        // 7. Overall sheet dimensions
        canvas.DrawHorizontalDimension(LayoutStyle.LayerAnnot, sx, sx + sw, sy + sh + 6.5, sy + sh + 1.0,
            $"{LayoutStyle.FormatNum(sheetL)} мм");
        canvas.DrawVerticalDimension(LayoutStyle.LayerAnnot, sy, sy + sh, sx - 6.0, sx - 1.0,
            $"{LayoutStyle.FormatNum(sheetW)} мм");

        // 8. Legend bar
        DrawCuttingMapLegend(canvas, zx, zy + zh - 4.2, zw, trim);
    }

    private static void DrawCuttingPartEdge(LayoutPageCanvas canvas, double? edgeMm, double x1, double y1, double x2, double y2)
    {
        if (edgeMm is not { } v || v <= 0) return;
        var widthPt = v > 1.2 ? 1.9 : 1.3;
        canvas.AddLine(LayoutStyle.LayerDrawing, x1, y1, x2, y2, LayoutStyle.EdgeColor(v), widthPt);
    }

    private static void DrawCuttingPartLabel(LayoutPageCanvas canvas, LayoutCuttingPlacementSpec pl, double rx, double ry, double rw, double rh)
    {
        var cx = rx + rw / 2.0;
        var cy = ry + rh / 2.0;
        var code = pl.Rotated ? $"{pl.Code} ↻" : pl.Code;
        var sizeLbl = $"{LayoutStyle.FormatNum(pl.PlacedWidthMm)}×{LayoutStyle.FormatNum(pl.PlacedHeightMm)}";

        if (rw >= 20.0 && rh >= 10.5)
        {
            var large = rw >= 32.0 && rh >= 18.0;
            var codeSz = large ? 7.2 : 6.2;
            var sizeSz = large ? 6.0 : 5.2;
            var dy = large ? 2.1 : 1.7;
            canvas.AddText(LayoutStyle.LayerAnnot, code, cx, cy - dy, LayoutStyle.AnchorCenterCenter,
                size: codeSz, bold: true, color: LayoutStyle.ColorInk, align: LayoutStyle.AlignCenter);
            canvas.AddText(LayoutStyle.LayerAnnot, sizeLbl, cx, cy + dy, LayoutStyle.AnchorCenterCenter,
                size: sizeSz, bold: false, color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);
        }
        else if (rw >= 13.5 && rh >= 7.0)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, code, cx, cy - 1.35, LayoutStyle.AnchorCenterCenter,
                size: 5.4, bold: true, color: LayoutStyle.ColorInk, align: LayoutStyle.AlignCenter);
            canvas.AddText(LayoutStyle.LayerAnnot, sizeLbl, cx, cy + 1.35, LayoutStyle.AnchorCenterCenter,
                size: 4.5, bold: false, color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignCenter);
        }
        else if (rw >= 7.5 && rh >= 3.8)
        {
            var shortCode = pl.Rotated ? $"{pl.Code}↻" : pl.Code;
            canvas.AddText(LayoutStyle.LayerAnnot, shortCode, cx, cy, LayoutStyle.AnchorCenterCenter,
                size: 4.8, bold: true, color: LayoutStyle.ColorInk, align: LayoutStyle.AlignCenter);
        }
        else if (rw >= 4.0 && rh >= 2.6)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, pl.Code, cx, cy, LayoutStyle.AnchorCenterCenter,
                size: 4.0, bold: true, color: LayoutStyle.ColorInk, align: LayoutStyle.AlignCenter);
        }
    }

    private static void DrawStripDimensionsRuler(
        LayoutPageCanvas canvas,
        IReadOnlyList<LayoutCuttingStripDimensionSpec> stripDims,
        bool horizontal,
        double sx,
        double sy,
        double sw,
        double sh,
        double sheetW,
        double scale)
    {
        if (stripDims.Count == 0) return;

        if (horizontal)
        {
            var rulerX = sx + sw + 3.2;
            foreach (var sd in stripDims)
            {
                if (sd.SizeMm <= 0.5) continue;
                var yBot = sy + (sheetW - sd.StartMm) * scale;
                var yTop = sy + (sheetW - (sd.StartMm + sd.SizeMm)) * scale;
                var spanPaper = Math.Abs(yBot - yTop);
                var color = sd.IsOffcut ? LayoutStyle.ColorMuted : LayoutStyle.ColorCutPrimary;

                canvas.AddLine(LayoutStyle.LayerAnnot, sx + sw + 0.8, yTop, rulerX + 1.2, yTop, color, 0.35);
                canvas.AddLine(LayoutStyle.LayerAnnot, sx + sw + 0.8, yBot, rulerX + 1.2, yBot, color, 0.35);
                canvas.AddLine(LayoutStyle.LayerAnnot, rulerX, yTop, rulerX, yBot, color, 0.45);

                if (spanPaper < 3.5) continue;
                var lbl = sd.IsOffcut ? $"ост. {LayoutStyle.FormatNum(sd.SizeMm)}" : LayoutStyle.FormatNum(sd.SizeMm);
                canvas.AddText(LayoutStyle.LayerAnnot, lbl, rulerX + 1.4, (yTop + yBot) / 2.0,
                    LayoutStyle.AnchorCenterLeft, size: spanPaper >= 6.0 ? 5.8 : 4.8,
                    bold: !sd.IsOffcut, color: color);
            }
        }
        else
        {
            var rulerY = sy - 3.2;
            foreach (var sd in stripDims)
            {
                if (sd.SizeMm <= 0.5) continue;
                var xLeft = sx + sd.StartMm * scale;
                var xRight = sx + (sd.StartMm + sd.SizeMm) * scale;
                var spanPaper = Math.Abs(xRight - xLeft);
                var color = sd.IsOffcut ? LayoutStyle.ColorMuted : LayoutStyle.ColorCutPrimary;

                canvas.AddLine(LayoutStyle.LayerAnnot, xLeft, sy - 0.8, xLeft, rulerY - 1.2, color, 0.35);
                canvas.AddLine(LayoutStyle.LayerAnnot, xRight, sy - 0.8, xRight, rulerY - 1.2, color, 0.35);
                canvas.AddLine(LayoutStyle.LayerAnnot, xLeft, rulerY, xRight, rulerY, color, 0.45);

                if (spanPaper < 5.5) continue;
                var lbl = sd.IsOffcut ? $"ост. {LayoutStyle.FormatNum(sd.SizeMm)}" : LayoutStyle.FormatNum(sd.SizeMm);
                canvas.AddText(LayoutStyle.LayerAnnot, lbl, (xLeft + xRight) / 2.0, rulerY - 1.2,
                    LayoutStyle.AnchorBottomCenter, size: spanPaper >= 10.0 ? 5.8 : 4.8,
                    bold: !sd.IsOffcut, color: color, align: LayoutStyle.AlignCenter);
            }
        }
    }

    private static void DrawCuttingMapLegend(LayoutPageCanvas canvas, double zx, double cy, double zw, double trim)
    {
        canvas.AddLine(LayoutStyle.LayerDrawing, zx + 2.5, cy - 3.2, zx + zw - 2.5, cy - 3.2, LayoutStyle.ColorGrid, 0.4);

        var curX = zx + 3.0;
        canvas.AddText(LayoutStyle.LayerAnnot, "Кромка:", curX, cy,
            LayoutStyle.AnchorCenterLeft, size: 6.0, bold: true, color: LayoutStyle.ColorMuted);
        curX += 12.5;

        (string Color, string Label)[] edgeLegend =
        [
            (LayoutStyle.ColorEdgeThin, "≤0,6"),
            (LayoutStyle.ColorEdgeMed, "≤1,2"),
            (LayoutStyle.ColorEdgeThick, ">1,2")
        ];
        foreach (var (color, lbl) in edgeLegend)
        {
            canvas.AddRect(LayoutStyle.LayerDrawing, curX, cy - 0.9, 4.0, 1.8, color, 0.3, color);
            canvas.AddText(LayoutStyle.LayerAnnot, lbl, curX + 4.8, cy,
                LayoutStyle.AnchorCenterLeft, size: 6.0, color: LayoutStyle.ColorInk);
            curX += 13.5;
        }

        canvas.AddLine(LayoutStyle.LayerDrilling, curX, cy, curX + 5.5, cy,
            LayoutStyle.ColorCutPrimary, 0.8, LayoutStyle.PatternDash);
        canvas.AddText(LayoutStyle.LayerAnnot, "1-й рез (полосы)", curX + 6.5, cy,
            LayoutStyle.AnchorCenterLeft, size: 6.0, color: LayoutStyle.ColorInk);
        curX += 30.0;

        canvas.AddLine(LayoutStyle.LayerDrilling, curX, cy, curX + 5.0, cy, LayoutStyle.ColorCutSecondary, 0.6);
        canvas.AddText(LayoutStyle.LayerAnnot, "2-й/3-й рез", curX + 6.0, cy,
            LayoutStyle.AnchorCenterLeft, size: 6.0, color: LayoutStyle.ColorInk);
        curX += 23.0;

        canvas.AddRect(LayoutStyle.LayerDrawing, curX, cy - 1.3, 4.2, 2.6, LayoutStyle.ColorBorder, 0.35, LayoutStyle.ColorOffcutFill);
        canvas.AddLine(LayoutStyle.LayerDrawing, curX, cy + 1.3, curX + 4.2, cy - 1.3, LayoutStyle.ColorOffcutHatch, 0.3);
        canvas.AddText(LayoutStyle.LayerAnnot, "Остаток", curX + 5.2, cy,
            LayoutStyle.AnchorCenterLeft, size: 6.0, color: LayoutStyle.ColorInk);
        curX += 19.0;

        canvas.AddText(LayoutStyle.LayerAnnot, $"↻ поворот 90°  |  опил. {LayoutStyle.FormatNum(trim)} мм", curX, cy,
            LayoutStyle.AnchorCenterLeft, size: 6.0, color: LayoutStyle.ColorMuted);
    }

    private static double DrawSheetInfoCard(
        LayoutPageCanvas canvas,
        LayoutCuttingSheetSpec sheet,
        double sheetL,
        double sheetW,
        double usableL,
        double usableW,
        double kerf,
        double trim,
        double x,
        double y,
        double w)
    {
        var primaryLbl = string.Equals(sheet.PrimaryCut, "vertical", StringComparison.OrdinalIgnoreCase)
            ? "Поперечные полосы"
            : "Продольные полосы";

        (string Text, bool Bold)[] lines =
        [
            ($"Лист: {LayoutStyle.FormatNum(sheetL)} × {LayoutStyle.FormatNum(sheetW)} мм  (листы: {sheet.SheetRangeLabel})", false),
            ($"Полезн.: {LayoutStyle.FormatNum(usableL)} × {LayoutStyle.FormatNum(usableW)} мм  |  Керф: {LayoutStyle.FormatNum(kerf)} мм", false),
            ($"Опиловка по краям: {LayoutStyle.FormatNum(trim)} мм", false),
            ($"Деталей на листе: {sheet.PartCount} шт. (позиций: {sheet.UniquePartCount})", false),
            ($"КИМ: {LayoutStyle.FormatNum(sheet.UtilizationPercent)}%  (дет. {LayoutStyle.FormatNum(sheet.PartsAreaSqM)} / обр. {LayoutStyle.FormatNum(sheet.WasteAreaSqM)} м²)", true),
            ($"Длина резов: {LayoutStyle.FormatNum(sheet.CutLengthMeters)} п.м. ({sheet.CutCount} резов)", false),
            ($"1-й рез: {primaryLbl}", false)
        ];

        const double relY = 9.5;
        const double lineStep = 4.4;
        var h = Math.Max(39.5, relY + (lines.Length - 1) * lineStep + 3.8);

        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, h, LayoutStyle.ColorBorder, 0.6, LayoutStyle.ColorPanelBg);
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 6.4, LayoutStyle.ColorBorder, 0.5, LayoutStyle.ColorHeaderBg);
        canvas.AddText(LayoutStyle.LayerAnnot,
            $"Карта №{sheet.MapNumber} · Плита {LayoutStyle.FormatNum(sheet.ThicknessMm)} мм",
            x + 2.5, y + 3.2, LayoutStyle.AnchorCenterLeft, size: 7.3, bold: true, color: LayoutStyle.ColorInk);

        for (var idx = 0; idx < lines.Length; idx++)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, lines[idx].Text, x + 2.5, y + relY + idx * lineStep,
                LayoutStyle.AnchorCenterLeft, size: 6.4, bold: lines[idx].Bold, color: LayoutStyle.ColorInk);
        }

        return h;
    }

    private static void DrawSheetPartsTable(
        LayoutPageCanvas canvas,
        IReadOnlyList<LayoutCuttingSheetPanelRowSpec> panelRows,
        double x,
        double y,
        double w,
        double maxH)
    {
        if (panelRows.Count == 0) return;

        string[] headers = ["Поз.", "Распил, мм", "Кромка", "Шт."];
        double[] baseWidths = [12.0, 22.0, 31.0, 11.0];
        var scaleW = w / baseWidths.Sum();
        var colWidths = baseWidths.Select(cw => cw * scaleW).ToArray();
        var edgeUsableW = Math.Max(colWidths[2] - 3.0, 10.0);

        var prepared = panelRows.Select(r =>
        {
            var cutStr = $"{LayoutStyle.FormatNum(r.CutWidthMm)}×{LayoutStyle.FormatNum(r.CutHeightMm)}";
            var edgeStr = LayoutStyle.WrapText(string.IsNullOrEmpty(r.EdgeSummary) ? "—" : r.EdgeSummary, edgeUsableW, 6.0);
            string[] vals = [r.Code, cutStr, edgeStr, r.QuantityOnSheet.ToString()];
            var maxLines = vals.Max(LayoutStyle.LineCount);
            var rowH = Math.Max(5.4, 2.2 + maxLines * 3.1);
            return (Values: vals, Height: rowH);
        }).ToList();

        const double headerH = 6.2;
        var availH = Math.Max(maxH - headerH, 12.0);
        var visible = new List<(string[] Values, double Height)>();
        var usedH = 0.0;
        foreach (var pr in prepared)
        {
            if (visible.Count > 0 && usedH + pr.Height > availH) break;
            visible.Add(pr);
            usedH += pr.Height;
        }

        var truncated = visible.Count < prepared.Count;
        var rowHeights = new List<double>(visible.Count + 1) { headerH };
        var cells = new List<IReadOnlyList<LayoutRenderTableCell>>(visible.Count + 1);

        var headerRow = new LayoutRenderTableCell[headers.Length];
        for (var ci = 0; ci < headers.Length; ci++)
        {
            var align = ci == 2 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
            headerRow[ci] = new LayoutRenderTableCell(headers[ci], 6.4, true, LayoutStyle.ColorInk, align, LayoutStyle.ColorTableHeaderBg);
        }
        cells.Add(headerRow);

        for (var idx = 0; idx < visible.Count; idx++)
        {
            var pr = visible[idx];
            rowHeights.Add(pr.Height);
            var bg = idx % 2 == 1 ? LayoutStyle.ColorPanelBg : LayoutStyle.ColorWhite;
            var dataRow = new LayoutRenderTableCell[headers.Length];
            for (var ci = 0; ci < headers.Length; ci++)
            {
                var align = ci == 2 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
                var bold = ci is 0 or 3;
                dataRow[ci] = new LayoutRenderTableCell(pr.Values[ci], 6.0, bold, LayoutStyle.ColorInk, align, bg);
            }
            cells.Add(dataRow);
        }

        var totalH = rowHeights.Sum();
        canvas.AddTable(LayoutStyle.LayerAnnot, x, y, w, totalH, colWidths, rowHeights, cells);

        if (truncated)
        {
            var rem = prepared.Count - visible.Count;
            canvas.AddText(LayoutStyle.LayerAnnot, $"+ ещё {rem} поз. (см. Задание на раскрой)",
                x + w, y + totalH + 2.8, LayoutStyle.AnchorCenterRight, size: 6.0, bold: true,
                color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignRight);
        }
    }

    private sealed record CardLine(string Text, double RelY, double Indent, bool Bold, bool IsWarn);
    private sealed record ParamsCardLayout(List<CardLine> Lines, double Height);
    private sealed record FooterCardLayout(List<CardLine> Lines, double Height, bool HasWarnings);
    private sealed record ScheduleRowData(string[] Values, double?[] EdgeVals, double Height);
    private sealed record SchedulePagePlan(ParamsCardLayout? ParamsLayout, List<ScheduleRowData> Rows, FooterCardLayout? FooterLayout);
}
