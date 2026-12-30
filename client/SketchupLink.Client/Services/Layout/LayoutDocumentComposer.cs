namespace SketchupLink.Client.Services.Layout;

/// <summary>
/// Composes a complete multi-page A4 landscape <see cref="LayoutRenderDocument"/> from a
/// <see cref="LayoutDrawingSpec"/>:
/// 1. Specification + 3D viewport + summary legend pages
/// 2. Procurement bill of materials pages
/// 3. Cutting workshop schedule + graphic sheet cutting map pages
/// 4. Individual deduplicated panel orthographic drilling/cutout maps
/// </summary>
public sealed class LayoutDocumentComposer
{
    private static readonly string[] SpecHeaders = ["Поз.", "Контейнер", "Готовый, мм", "Распил, мм", "Кромка", "Отв.", "Выр.", "Кол-во"];
    private static readonly double[] SpecBaseWidths = [13.0, 39.0, 25.0, 22.0, 26.5, 10.0, 10.0, 13.5];
    private const double SpecHeaderHMm = 7.5;
    private const double SpecMinRowHMm = 6.6;
    private const double SpecRowPadMm = 3.0;
    private const double SpecRowLineHMm = 3.6;
    private const double SpecCellFontSize = 6.8;
    private const double SpecCellHPadMm = 4.0;
    private const double SpecPage1WMm = 159.0;
    private const double SpecContWMm = 271.0;
    private const double SpecMaxHMm = 172.0;

    private static readonly string[] ProcHeaders = ["№", "Категория", "Наименование", "Ед.", "По проекту", "К закупке", "Примечание"];
    private static readonly double[] ProcWidths = [11.0, 28.0, 96.0, 14.0, 24.0, 26.0, 72.0];
    private const double ProcHeaderHMm = 7.8;
    private const double ProcMinRowHMm = 7.0;
    private const double ProcRowPadMm = 3.2;
    private const double ProcRowLineHMm = 3.8;
    private const double ProcCellFontSize = 7.2;
    private const double ProcCellHPadMm = 4.0;
    private const double ProcTableWMm = 271.0;
    private const double ProcMaxHMm = 172.0;
    private const double ProcNotesGapMm = 5.0;

    private readonly LayoutDrawingSpec _spec;

    public LayoutDocumentComposer(LayoutDrawingSpec spec)
    {
        _spec = spec;
    }

    public static LayoutRenderDocument Compose(LayoutDrawingSpec spec) =>
        new LayoutDocumentComposer(spec).ComposeDocument();

    public LayoutRenderDocument ComposeDocument()
    {
        var specPlan = BuildSpecPagesPlan();
        var procPlan = BuildProcurementPagesPlan();
        var cuttingComposer = new LayoutCuttingPagesComposer(_spec);
        var panelComposer = new LayoutPanelPagesComposer(_spec);

        var totalPages =
            Math.Max(specPlan.Count, 1) +
            Math.Max(procPlan.Count, 1) +
            cuttingComposer.TotalPageCount +
            panelComposer.TotalPageCount;

        var pages = new List<LayoutRenderPage>(totalPages);
        var pageNum = 1;

        pageNum = BuildSpecificationPages(pages, specPlan, pageNum, totalPages);
        pageNum = BuildProcurementPages(pages, procPlan, pageNum, totalPages);
        pageNum = cuttingComposer.BuildPages(pages, pageNum, totalPages);
        panelComposer.BuildPages(pages, pageNum, totalPages);

        var panelIds = _spec.UniquePanels
            .SelectMany(p => p.PanelIds)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new LayoutRenderDocument(
            ProjectId: _spec.ProjectId,
            PanelIds: panelIds,
            PageWidthMm: LayoutStyle.PageWMm,
            PageHeightMm: LayoutStyle.PageHMm,
            FontFamily: LayoutStyle.FontFamily,
            Layers: LayoutStyle.DefaultLayers,
            Pages: pages);
    }

    // --- Specification & 3D View Pages -----------------------------------------

    private List<SpecPagePlan> BuildSpecPagesPlan()
    {
        var availH = SpecMaxHMm - SpecHeaderHMm;
        if (_spec.UniquePanels.Count == 0)
        {
            return [new SpecPagePlan(SpecPage1WMm, ScaleWidths(SpecBaseWidths, SpecPage1WMm), [])];
        }

        var pages = new List<SpecPagePlan>();
        var currentWidth = SpecPage1WMm;
        var currentColWidths = ScaleWidths(SpecBaseWidths, currentWidth);
        var currentRows = new List<TableRowData>();
        var usedH = 0.0;

        foreach (var panel in _spec.UniquePanels)
        {
            var row = PrepareSpecRow(panel, currentColWidths);
            if (currentRows.Count > 0 && usedH + row.Height > availH)
            {
                pages.Add(new SpecPagePlan(currentWidth, currentColWidths, currentRows));
                currentWidth = SpecContWMm;
                currentColWidths = ScaleWidths(SpecBaseWidths, currentWidth);
                currentRows = [];
                usedH = 0.0;
                row = PrepareSpecRow(panel, currentColWidths);
            }

            var clamped = row with { Height = Math.Min(row.Height, availH) };
            currentRows.Add(clamped);
            usedH += clamped.Height;
        }

        if (currentRows.Count > 0)
        {
            pages.Add(new SpecPagePlan(currentWidth, currentColWidths, currentRows));
        }

        return pages;
    }

    private static TableRowData PrepareSpecRow(LayoutUniquePanelSpec panel, double[] colWidths)
    {
        var containerUsableW = Math.Max(colWidths[1] - SpecCellHPadMm, 8.0);
        var edgeUsableW = Math.Max(colWidths[4] - SpecCellHPadMm, 8.0);

        var containers = LayoutStyle.FormatContainerNamesMultiline(panel.ContainerNames, containerUsableW, SpecCellFontSize);
        var sizeStr = $"{LayoutStyle.FormatNum(panel.WidthMm)}×{LayoutStyle.FormatNum(panel.HeightMm)}×{LayoutStyle.FormatNum(panel.ThicknessMm)}";
        var cutStr = $"{LayoutStyle.FormatNum(panel.CutWidthMm)}×{LayoutStyle.FormatNum(panel.CutHeightMm)}";
        var edgeStr = LayoutStyle.WrapText(string.IsNullOrEmpty(panel.EdgeSummary) ? "—" : panel.EdgeSummary, edgeUsableW, SpecCellFontSize);
        var holesStr = panel.Holes.Count.ToString();
        var cutoutsStr = panel.Cutouts.Count.ToString();
        var qtyStr = $"{panel.Quantity} шт.";

        string[] values = [panel.Code, containers, sizeStr, cutStr, edgeStr, holesStr, cutoutsStr, qtyStr];
        var maxLines = values.Max(LayoutStyle.LineCount);
        var rowH = Math.Max(SpecMinRowHMm, SpecRowPadMm + maxLines * SpecRowLineHMm);

        return new TableRowData(values, rowH);
    }

    private int BuildSpecificationPages(
        List<LayoutRenderPage> pages,
        List<SpecPagePlan> planList,
        int startPageNum,
        int totalPages)
    {
        var pageNum = startPageNum;
        for (var idx = 0; idx < planList.Count; idx++)
        {
            var plan = planList[idx];
            var tabName = idx == 0 ? "Спецификация" : $"Спецификация ({idx + 1})";
            var canvas = new LayoutPageCanvas(tabName);
            var title = idx == 0
                ? $"{_spec.DrawingName} — Спецификация деталей"
                : $"{_spec.DrawingName} — Спецификация (продолж.)";

            canvas.DrawPageFrame(title, _spec.GeneratedAtIso, pageNum, totalPages);

            if (idx == 0)
            {
                Draw3dViewportPanel(canvas, 13.0, 25.0, 108.0, 108.0);
                DrawProjectSummaryCard(canvas, 13.0, 136.0, 108.0, 61.0);
                DrawSpecTable(canvas, plan, 125.0, 25.0);
            }
            else
            {
                DrawSpecTable(canvas, plan, 13.0, 25.0);
            }

            pages.Add(canvas.Build());
            pageNum++;
        }

        return pageNum;
    }

    private static void Draw3dViewportPanel(LayoutPageCanvas canvas, double x, double y, double w, double h)
    {
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, h, LayoutStyle.ColorBorder, 0.6, LayoutStyle.ColorWhite);
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 6.5, LayoutStyle.ColorBorder, 0.5, LayoutStyle.ColorHeaderBg);
        canvas.AddText(LayoutStyle.LayerAnnot, "Общий 3D-вид изделия (SketchUp)", x + 2.5, y + 3.25,
            LayoutStyle.AnchorCenterLeft, size: 7.5, bold: true, color: LayoutStyle.ColorInk);

        canvas.AddViewport3d(
            layer: LayoutStyle.LayerModel,
            x: x + 1.5,
            y: y + 7.5,
            w: w - 3.0,
            h: h - 9.0,
            fallbackText: "3D-вид недоступен\n(загрузите проект в SketchUp)",
            fallbackLayer: LayoutStyle.LayerAnnot);
    }

    private void DrawProjectSummaryCard(LayoutPageCanvas canvas, double x, double y, double w, double h)
    {
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, h, LayoutStyle.ColorBorder, 0.6, LayoutStyle.ColorPanelBg);
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 6.5, LayoutStyle.ColorBorder, 0.5, LayoutStyle.ColorHeaderBg);
        canvas.AddText(LayoutStyle.LayerAnnot, "Сводка и условные обозначения", x + 2.5, y + 3.25,
            LayoutStyle.AnchorCenterLeft, size: 7.5, bold: true, color: LayoutStyle.ColorInk);

        var summary = _spec.Summary;
        var edgeLine = summary.EdgeTotals.Count == 0
            ? "Без кромки"
            : string.Join("; ", summary.EdgeTotals.Select(e =>
                $"{LayoutStyle.FormatNum(e.ThicknessMm)} мм — {LayoutStyle.FormatNum(e.TotalMeters)} м"));

        string[] lines =
        [
            $"Всего деталей: {summary.TotalPanelCount} шт.  (уникальных позиций: {summary.UniquePanelCount})",
            $"Площадь деталей: {LayoutStyle.FormatNum(summary.TotalAreaSqM)} м²",
            $"Присадка: {summary.TotalHoleCount} отв.  |  Вырезы: {summary.TotalCutoutCount} шт.",
            $"Кромка: {edgeLine}"
        ];

        var curY = y + 10.2;
        foreach (var line in lines)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, line, x + 3.0, curY,
                LayoutStyle.AnchorCenterLeft, size: 7.4, bold: false, color: LayoutStyle.ColorInk);
            curY += 5.2;
        }

        canvas.AddLine(LayoutStyle.LayerDrawing, x + 2.5, y + 32.8, x + w - 2.5, y + 32.8, LayoutStyle.ColorGrid, 0.5);

        canvas.AddText(LayoutStyle.LayerAnnot, "Кромка:", x + 3.0, y + 38.0,
            LayoutStyle.AnchorCenterLeft, size: 7.0, bold: true, color: LayoutStyle.ColorMuted);
        (string Color, string Label, double OffsetX)[] edgeLegend =
        [
            (LayoutStyle.ColorEdgeThin, "≤0,6 мм", 21.0),
            (LayoutStyle.ColorEdgeMed, "≤1,2 мм", 49.0),
            (LayoutStyle.ColorEdgeThick, ">1,2 мм", 77.0)
        ];
        foreach (var (color, label, offsetX) in edgeLegend)
        {
            canvas.AddRect(LayoutStyle.LayerDrawing, x + offsetX, y + 36.7, 5.5, 2.6, color, 0.5, color);
            canvas.AddText(LayoutStyle.LayerAnnot, label, x + offsetX + 7.0, y + 38.0,
                LayoutStyle.AnchorCenterLeft, size: 7.0, color: LayoutStyle.ColorInk);
        }

        canvas.AddText(LayoutStyle.LayerAnnot, "Отв.:", x + 3.0, y + 45.2,
            LayoutStyle.AnchorCenterLeft, size: 7.0, bold: true, color: LayoutStyle.ColorMuted);
        (string Stroke, string Fill, string Label, double OffsetX)[] holeLegend =
        [
            (LayoutStyle.ColorFace5Stroke, LayoutStyle.ColorFace5Fill, "Верх (5)", 21.0),
            (LayoutStyle.ColorFace6Stroke, LayoutStyle.ColorFace6Fill, "Низ (6)", 50.0),
            (LayoutStyle.ColorEdgeHoleStroke, LayoutStyle.ColorEdgeHoleFill, "Торцы (1–4)", 76.0)
        ];
        foreach (var (stroke, fill, label, offsetX) in holeLegend)
        {
            canvas.AddCircle(LayoutStyle.LayerDrilling, x + offsetX + 2.0, y + 45.2, 1.8, stroke, 0.8, fill);
            canvas.AddText(LayoutStyle.LayerAnnot, label, x + offsetX + 5.5, y + 45.2,
                LayoutStyle.AnchorCenterLeft, size: 7.0, color: LayoutStyle.ColorInk);
        }

        canvas.AddText(LayoutStyle.LayerAnnot, "Вырез:", x + 3.0, y + 51.8,
            LayoutStyle.AnchorCenterLeft, size: 7.0, bold: true, color: LayoutStyle.ColorMuted);
        canvas.AddRect(LayoutStyle.LayerDrilling, x + 21.0, y + 50.3, 5.5, 3.0,
            LayoutStyle.ColorCutoutStroke, 0.8, LayoutStyle.ColorCutoutFill);
        canvas.AddText(LayoutStyle.LayerAnnot, "Сквозной вырез / паз / скругл. (В-1, В-2…)", x + 28.0, y + 51.8,
            LayoutStyle.AnchorCenterLeft, size: 6.8, color: LayoutStyle.ColorInk);

        canvas.AddText(LayoutStyle.LayerAnnot, "Одинаковые детали сгруппированы с указанием количества.",
            x + 3.0, y + 57.6, LayoutStyle.AnchorCenterLeft, size: 6.4, color: LayoutStyle.ColorMuted);
    }

    private static void DrawSpecTable(LayoutPageCanvas canvas, SpecPagePlan plan, double x, double y)
    {
        var rowHeights = new List<double>(plan.Rows.Count + 1) { SpecHeaderHMm };
        var cells = new List<IReadOnlyList<LayoutRenderTableCell>>(plan.Rows.Count + 1);

        var headerRow = new LayoutRenderTableCell[SpecHeaders.Length];
        for (var ci = 0; ci < SpecHeaders.Length; ci++)
        {
            var align = ci is 1 or 4 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
            headerRow[ci] = new LayoutRenderTableCell(SpecHeaders[ci], 7.0, true, LayoutStyle.ColorInk, align, LayoutStyle.ColorTableHeaderBg);
        }
        cells.Add(headerRow);

        for (var idx = 0; idx < plan.Rows.Count; idx++)
        {
            var row = plan.Rows[idx];
            rowHeights.Add(row.Height);
            var bg = idx % 2 == 1 ? LayoutStyle.ColorPanelBg : LayoutStyle.ColorWhite;
            var dataRow = new LayoutRenderTableCell[SpecHeaders.Length];
            for (var ci = 0; ci < SpecHeaders.Length; ci++)
            {
                var align = ci is 1 or 4 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
                var bold = ci is 0 or 7;
                var color = ci == 6 && row.Values[ci] != "0" ? LayoutStyle.ColorCutoutStroke : LayoutStyle.ColorInk;
                dataRow[ci] = new LayoutRenderTableCell(row.Values[ci], SpecCellFontSize, bold, color, align, bg);
            }
            cells.Add(dataRow);
        }

        var totalH = rowHeights.Sum();
        canvas.AddTable(LayoutStyle.LayerAnnot, x, y, plan.Width, totalH, plan.ColWidths, rowHeights, cells);
    }

    // --- Procurement Pages -----------------------------------------------------

    private List<ProcurementPagePlan> BuildProcurementPagesPlan()
    {
        var data = ProcurementPlanBuilder.Build(_spec);
        var notesLayout = BuildNotesLayout(data.Notes, ProcTableWMm);
        var rows = data.Items.Select((item, idx) => PrepareProcurementRow(item, idx + 1)).ToList();

        var availH = ProcMaxHMm - ProcHeaderHMm;
        if (rows.Count == 0)
        {
            return [new ProcurementPagePlan([], notesLayout)];
        }

        var pages = new List<ProcurementPagePlan>();
        var currentRows = new List<TableRowData>();
        var usedH = 0.0;

        foreach (var row in rows)
        {
            if (currentRows.Count > 0 && usedH + row.Height > availH)
            {
                pages.Add(new ProcurementPagePlan(currentRows, null));
                currentRows = [];
                usedH = 0.0;
            }
            var clamped = row with { Height = Math.Min(row.Height, availH) };
            currentRows.Add(clamped);
            usedH += clamped.Height;
        }

        if (usedH + ProcNotesGapMm + notesLayout.Height <= availH)
        {
            pages.Add(new ProcurementPagePlan(currentRows, notesLayout));
        }
        else
        {
            pages.Add(new ProcurementPagePlan(currentRows, null));
            pages.Add(new ProcurementPagePlan([], notesLayout));
        }

        return pages;
    }

    private static TableRowData PrepareProcurementRow(ProcurementItem item, int index)
    {
        var nameW = Math.Max(ProcWidths[2] - ProcCellHPadMm, 12.0);
        var noteW = Math.Max(ProcWidths[6] - ProcCellHPadMm, 12.0);

        var nameWrapped = LayoutStyle.WrapText(item.Name, nameW, ProcCellFontSize);
        var noteWrapped = LayoutStyle.WrapText(item.Note, noteW, ProcCellFontSize);

        string[] values = [index.ToString(), item.Category, nameWrapped, item.Unit, item.Net, item.Buy, noteWrapped];
        var maxLines = values.Max(LayoutStyle.LineCount);
        var rowH = Math.Max(ProcMinRowHMm, ProcRowPadMm + maxLines * ProcRowLineHMm);
        return new TableRowData(values, rowH);
    }

    private static NotesCardLayout BuildNotesLayout(IReadOnlyList<string> notes, double cardW)
    {
        var usableW = Math.Max(cardW - 6.0, 40.0);
        var lines = new List<NoteDisplayLine>();
        var relY = 10.0;

        for (var idx = 0; idx < notes.Count; idx++)
        {
            if (idx > 0) relY += 4.6;
            var wrapped = LayoutStyle.WrapText($"• {notes[idx]}", usableW, 7.0).Split('\n');
            for (var lIdx = 0; lIdx < wrapped.Length; lIdx++)
            {
                if (lIdx > 0) relY += 3.7;
                lines.Add(new NoteDisplayLine(wrapped[lIdx], relY, lIdx > 0 ? 2.5 : 0.0));
            }
        }

        var height = Math.Max(20.0, relY + 3.5);
        return new NotesCardLayout(lines, height);
    }

    private int BuildProcurementPages(
        List<LayoutRenderPage> pages,
        List<ProcurementPagePlan> planList,
        int startPageNum,
        int totalPages)
    {
        var pageNum = startPageNum;
        for (var idx = 0; idx < planList.Count; idx++)
        {
            var plan = planList[idx];
            var tabName = idx == 0 ? "Ведомость закупки" : $"Ведомость закупки ({idx + 1})";
            var canvas = new LayoutPageCanvas(tabName);
            var title = idx == 0
                ? $"{_spec.DrawingName} — Ведомость материалов и фурнитуры"
                : $"{_spec.DrawingName} — Ведомость материалов и фурнитуры (продолж.)";

            canvas.DrawPageFrame(title, _spec.GeneratedAtIso, pageNum, totalPages);

            var curY = 25.0;
            if (plan.Rows.Count > 0)
            {
                var tableH = DrawProcurementTable(canvas, plan.Rows, 13.0, curY);
                curY += tableH + ProcNotesGapMm;
            }
            if (plan.NotesLayout is not null)
            {
                DrawProcurementNotesCard(canvas, plan.NotesLayout, 13.0, curY, ProcTableWMm);
            }

            pages.Add(canvas.Build());
            pageNum++;
        }

        return pageNum;
    }

    private static double DrawProcurementTable(LayoutPageCanvas canvas, List<TableRowData> rows, double x, double y)
    {
        var rowHeights = new List<double>(rows.Count + 1) { ProcHeaderHMm };
        var cells = new List<IReadOnlyList<LayoutRenderTableCell>>(rows.Count + 1);

        var headerRow = new LayoutRenderTableCell[ProcHeaders.Length];
        for (var ci = 0; ci < ProcHeaders.Length; ci++)
        {
            var align = ci is 1 or 2 or 6 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
            headerRow[ci] = new LayoutRenderTableCell(ProcHeaders[ci], 7.4, true, LayoutStyle.ColorInk, align, LayoutStyle.ColorTableHeaderBg);
        }
        cells.Add(headerRow);

        for (var idx = 0; idx < rows.Count; idx++)
        {
            var row = rows[idx];
            rowHeights.Add(row.Height);
            var bg = idx % 2 == 1 ? LayoutStyle.ColorPanelBg : LayoutStyle.ColorWhite;
            var dataRow = new LayoutRenderTableCell[ProcHeaders.Length];
            for (var ci = 0; ci < ProcHeaders.Length; ci++)
            {
                var align = ci is 1 or 2 or 6 ? LayoutStyle.AlignLeft : LayoutStyle.AlignCenter;
                var bold = ci is 0 or 5;
                var color = ci == 6 ? LayoutStyle.ColorMuted : LayoutStyle.ColorInk;
                dataRow[ci] = new LayoutRenderTableCell(row.Values[ci], ProcCellFontSize, bold, color, align, bg);
            }
            cells.Add(dataRow);
        }

        var totalH = rowHeights.Sum();
        canvas.AddTable(LayoutStyle.LayerAnnot, x, y, ProcTableWMm, totalH, ProcWidths, rowHeights, cells);
        return totalH;
    }

    private static void DrawProcurementNotesCard(LayoutPageCanvas canvas, NotesCardLayout notesLayout, double x, double y, double w)
    {
        var h = notesLayout.Height;
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, h, LayoutStyle.ColorBorder, 0.6, LayoutStyle.ColorPanelBg);
        canvas.AddRect(LayoutStyle.LayerDrawing, x, y, w, 6.5, LayoutStyle.ColorBorder, 0.5, LayoutStyle.ColorHeaderBg);
        canvas.AddText(LayoutStyle.LayerAnnot, "Примечания по закупке и необходимый инструмент",
            x + 3.0, y + 3.25, LayoutStyle.AnchorCenterLeft, size: 7.5, bold: true, color: LayoutStyle.ColorInk);

        foreach (var line in notesLayout.Lines)
        {
            canvas.AddText(LayoutStyle.LayerAnnot, line.Text, x + 3.0 + line.Indent, y + line.RelY,
                LayoutStyle.AnchorCenterLeft, size: 7.0, bold: false, color: LayoutStyle.ColorInk);
        }
    }

    private static double[] ScaleWidths(double[] baseWidths, double targetW)
    {
        var scale = targetW / baseWidths.Sum();
        return baseWidths.Select(cw => cw * scale).ToArray();
    }

    private sealed record TableRowData(string[] Values, double Height);
    private sealed record SpecPagePlan(double Width, double[] ColWidths, List<TableRowData> Rows);
    private sealed record NoteDisplayLine(string Text, double RelY, double Indent);
    private sealed record NotesCardLayout(List<NoteDisplayLine> Lines, double Height);
    private sealed record ProcurementPagePlan(List<TableRowData> Rows, NotesCardLayout? NotesLayout);
}
