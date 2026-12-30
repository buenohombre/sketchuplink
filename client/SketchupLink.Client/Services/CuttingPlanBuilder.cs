using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace SketchupLink.Client.Services;

/// <summary>
/// Parameters for panel saw / CNC beam saw sheet cutting optimization.
/// </summary>
public sealed record LayoutCuttingOptions(
    [property: JsonPropertyName("sheet_length_mm")] double SheetLengthMm = LayoutCuttingOptions.DefaultSheetLengthMm,
    [property: JsonPropertyName("sheet_width_mm")] double SheetWidthMm = LayoutCuttingOptions.DefaultSheetWidthMm,
    [property: JsonPropertyName("kerf_mm")] double KerfMm = LayoutCuttingOptions.DefaultKerfMm,
    [property: JsonPropertyName("trim_mm")] double TrimMm = LayoutCuttingOptions.DefaultTrimMm,
    [property: JsonPropertyName("allow_rotation")] bool AllowRotation = true)
{
    public const double DefaultSheetLengthMm = 2800.0;
    public const double DefaultSheetWidthMm = 2070.0;
    public const double DefaultKerfMm = 4.0;
    public const double DefaultTrimMm = 10.0;

    public static LayoutCuttingOptions Default { get; } = new();

    public LayoutCuttingOptions NormalizeAndValidate()
    {
        var length = Math.Round(SheetLengthMm, 2);
        var width = Math.Round(SheetWidthMm, 2);
        var kerf = Math.Round(KerfMm, 2);
        var trim = Math.Round(TrimMm, 2);

        if (!double.IsFinite(length) || length < 300 || length > 10000)
        {
            throw new ArgumentException("Длина листа должна быть от 300 до 10000 мм.");
        }
        if (!double.IsFinite(width) || width < 300 || width > 10000)
        {
            throw new ArgumentException("Ширина листа должна быть от 300 до 10000 мм.");
        }
        if (!double.IsFinite(kerf) || kerf < 0 || kerf > 50)
        {
            throw new ArgumentException("Ширина пропила должна быть от 0 до 50 мм.");
        }
        if (!double.IsFinite(trim) || trim < 0 || trim > 200)
        {
            throw new ArgumentException("Опиловка краёв листа должна быть от 0 до 200 мм.");
        }

        // Keep the longer side as horizontal sheet length (X) so A4 landscape maps look natural.
        if (width > length)
        {
            (length, width) = (width, length);
        }

        var usableL = length - 2.0 * trim;
        var usableW = width - 2.0 * trim;
        if (usableL < 100 || usableW < 100)
        {
            throw new ArgumentException(
                "Полезный размер листа после опиловки слишком мал (должен быть не менее 100×100 мм).");
        }

        return new LayoutCuttingOptions(length, width, kerf, trim, AllowRotation);
    }
}

/// <summary>
/// 2D 3-stage guillotine strip cutting optimizer for furniture panel saws (форматно-раскроечные
/// станки и пильные центры ЧПУ). Groups parts by sheet thickness, tries horizontal and vertical
/// primary strip cuts across multiple sorting heuristics, and extracts exact cut lines, strip
/// dimensions, usable offcuts, utilization (КИМ), and deduplicated cutting maps.
/// </summary>
public static class CuttingPlanBuilder
{
    private const double Eps = 0.01;
    private const double UsableOffcutMinSideMm = 120.0;

    public static LayoutCuttingPlanSpec Build(
        IReadOnlyList<LayoutUniquePanelSpec> uniquePanels,
        LayoutCuttingOptions? rawOptions = null)
    {
        var options = (rawOptions ?? LayoutCuttingOptions.Default).NormalizeAndValidate();
        var usableL = Round2(options.SheetLengthMm - 2.0 * options.TrimMm);
        var usableW = Round2(options.SheetWidthMm - 2.0 * options.TrimMm);
        var sheetAreaMm2 = options.SheetLengthMm * options.SheetWidthMm;

        var maps = new List<LayoutCuttingSheetSpec>();
        var thicknessSummaries = new List<LayoutCuttingThicknessSummarySpec>();
        var unplaced = new List<LayoutUnplacedPanelSpec>();
        var mapNumbersByPanelCode = new Dictionary<string, SortedSet<int>>(StringComparer.Ordinal);

        var nextMapNumber = 1;
        var totalSheetsAll = 0;
        var totalPlacedPartsAll = 0;
        var totalPartsAreaMm2All = 0.0;
        var totalCutLengthMmAll = 0.0;

        var groupsByThickness = uniquePanels
            .GroupBy(p => Round2(p.ThicknessMm))
            .OrderBy(g => g.Key);

        foreach (var group in groupsByThickness)
        {
            var thicknessMm = group.Key;
            var items = new List<CutItem>();

            foreach (var panel in group)
            {
                var cutW = panel.CutWidthMm > Eps ? Round2(panel.CutWidthMm) : Round2(panel.WidthMm);
                var cutH = panel.CutHeightMm > Eps ? Round2(panel.CutHeightMm) : Round2(panel.HeightMm);

                var fitsNormal = cutW <= usableL + Eps && cutH <= usableW + Eps;
                var fitsRotated = options.AllowRotation && cutH <= usableL + Eps && cutW <= usableW + Eps;

                if (!fitsNormal && !fitsRotated)
                {
                    unplaced.Add(new LayoutUnplacedPanelSpec(
                        Code: panel.Code,
                        ThicknessMm: thicknessMm,
                        CutWidthMm: cutW,
                        CutHeightMm: cutH,
                        Quantity: panel.Quantity,
                        Reason: $"Размер {FormatNum(cutW)}×{FormatNum(cutH)} мм превышает полезную зону листа {FormatNum(usableL)}×{FormatNum(usableW)} мм"));
                    continue;
                }

                for (var q = 0; q < panel.Quantity; q++)
                {
                    items.Add(new CutItem(panel, cutW, cutH));
                }
            }

            if (items.Count == 0)
            {
                continue;
            }

            var bestSheets = OptimizeForThickness(items, usableL, usableW, options);
            var materializedSheets = bestSheets
                .Select(s => MaterializeSheet(s, thicknessMm, options, usableL, usableW))
                .ToList();

            // Deduplicate identical sheet layouts within the same thickness.
            var deduped = new List<(MaterializedSheet Sheet, int Quantity)>();
            var bySignature = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var sheet in materializedSheets)
            {
                if (bySignature.TryGetValue(sheet.Signature, out var existingIdx))
                {
                    var cur = deduped[existingIdx];
                    deduped[existingIdx] = (cur.Sheet, cur.Quantity + 1);
                }
                else
                {
                    bySignature[sheet.Signature] = deduped.Count;
                    deduped.Add((sheet, 1));
                }
            }

            var sheetIndexInThickness = 1;
            var thicknessTotalSheets = 0;
            var thicknessTotalParts = 0;
            var thicknessPartsAreaMm2 = 0.0;
            var thicknessCutLengthMm = 0.0;

            foreach (var (sheet, qty) in deduped)
            {
                var mapNumber = nextMapNumber++;
                var firstSheetIdx = sheetIndexInThickness;
                var lastSheetIdx = sheetIndexInThickness + qty - 1;
                sheetIndexInThickness += qty;

                var sheetRangeLabel = qty == 1
                    ? firstSheetIdx.ToString(CultureInfo.InvariantCulture)
                    : $"{firstSheetIdx}–{lastSheetIdx}";

                var sheetPartsAreaMm2 = sheet.Placements.Sum(p => p.PlacedWidthMm * p.PlacedHeightMm);
                var utilizationPct = sheetAreaMm2 > 0 ? Math.Round(sheetPartsAreaMm2 / sheetAreaMm2 * 100.0, 1) : 0.0;
                var partsAreaSqM = Math.Round(sheetPartsAreaMm2 / 1_000_000.0, 2);
                var wasteAreaSqM = Math.Round(Math.Max(0.0, sheetAreaMm2 - sheetPartsAreaMm2) / 1_000_000.0, 2);
                var cutLengthMeters = Math.Round(sheet.TotalCutLengthMm / 1000.0, 2);

                foreach (var placement in sheet.Placements)
                {
                    if (!mapNumbersByPanelCode.TryGetValue(placement.Code, out var set))
                    {
                        set = [];
                        mapNumbersByPanelCode[placement.Code] = set;
                    }
                    set.Add(mapNumber);
                }

                var sheetSummaryRows = sheet.Placements
                    .GroupBy(p => p.Code, StringComparer.Ordinal)
                    .OrderBy(g => g.First().Position)
                    .Select(g =>
                    {
                        var first = g.First();
                        return new LayoutCuttingSheetPanelRowSpec(
                            Code: first.Code,
                            CutWidthMm: first.CutWidthMm,
                            CutHeightMm: first.CutHeightMm,
                            EdgeSummary: first.EdgeSummary,
                            QuantityOnSheet: g.Count());
                    })
                    .ToArray();

                maps.Add(new LayoutCuttingSheetSpec(
                    MapNumber: mapNumber,
                    ThicknessMm: thicknessMm,
                    Quantity: qty,
                    SheetRangeLabel: sheetRangeLabel,
                    PrimaryCut: sheet.PrimaryCut,
                    PartCount: sheet.Placements.Count,
                    UniquePartCount: sheetSummaryRows.Length,
                    UtilizationPercent: utilizationPct,
                    PartsAreaSqM: partsAreaSqM,
                    WasteAreaSqM: wasteAreaSqM,
                    CutLengthMeters: cutLengthMeters,
                    CutCount: sheet.Cuts.Count,
                    Placements: sheet.Placements,
                    Cuts: sheet.Cuts,
                    StripDimensions: sheet.StripDimensions,
                    Offcuts: sheet.Offcuts,
                    PanelRows: sheetSummaryRows));

                thicknessTotalSheets += qty;
                thicknessTotalParts += sheet.Placements.Count * qty;
                thicknessPartsAreaMm2 += sheetPartsAreaMm2 * qty;
                thicknessCutLengthMm += sheet.TotalCutLengthMm * qty;
            }

            var thicknessSheetAreaMm2 = thicknessTotalSheets * sheetAreaMm2;
            var thicknessUtilPct = thicknessSheetAreaMm2 > 0
                ? Math.Round(thicknessPartsAreaMm2 / thicknessSheetAreaMm2 * 100.0, 1)
                : 0.0;

            thicknessSummaries.Add(new LayoutCuttingThicknessSummarySpec(
                ThicknessMm: thicknessMm,
                SheetCount: thicknessTotalSheets,
                MapCount: deduped.Count,
                PartCount: thicknessTotalParts,
                PartsAreaSqM: Math.Round(thicknessPartsAreaMm2 / 1_000_000.0, 2),
                TotalSheetAreaSqM: Math.Round(thicknessSheetAreaMm2 / 1_000_000.0, 2),
                UtilizationPercent: thicknessUtilPct,
                CutLengthMeters: Math.Round(thicknessCutLengthMm / 1000.0, 2)));

            totalSheetsAll += thicknessTotalSheets;
            totalPlacedPartsAll += thicknessTotalParts;
            totalPartsAreaMm2All += thicknessPartsAreaMm2;
            totalCutLengthMmAll += thicknessCutLengthMm;
        }

        var totalSheetAreaMm2All = totalSheetsAll * sheetAreaMm2;
        var avgUtilPct = totalSheetAreaMm2All > 0
            ? Math.Round(totalPartsAreaMm2All / totalSheetAreaMm2All * 100.0, 1)
            : 0.0;

        var scheduleRows = uniquePanels
            .OrderBy(p => Round2(p.ThicknessMm))
            .ThenBy(p => p.Position)
            .Select(p =>
            {
                var mapNums = mapNumbersByPanelCode.TryGetValue(p.Code, out var set)
                    ? set.ToArray()
                    : [];
                var mapLabel = mapNums.Length == 0
                    ? "—"
                    : string.Join(", ", mapNums.Select(n => $"№{n}"));
                return new LayoutCuttingScheduleRowSpec(
                    Position: p.Position,
                    Code: p.Code,
                    ContainerNames: p.ContainerNames,
                    ThicknessMm: p.ThicknessMm,
                    WidthMm: p.WidthMm,
                    HeightMm: p.HeightMm,
                    CutWidthMm: p.CutWidthMm,
                    CutHeightMm: p.CutHeightMm,
                    Edge1Mm: p.Edge1Mm,
                    Edge2Mm: p.Edge2Mm,
                    Edge3Mm: p.Edge3Mm,
                    Edge4Mm: p.Edge4Mm,
                    Quantity: p.Quantity,
                    HoleCount: p.Holes.Count,
                    CutoutCount: p.Cutouts.Count,
                    MapNumbersLabel: mapLabel);
            })
            .ToArray();

        return new LayoutCuttingPlanSpec(
            Options: options,
            UsableLengthMm: usableL,
            UsableWidthMm: usableW,
            TotalSheetCount: totalSheetsAll,
            TotalMapCount: maps.Count,
            TotalPlacedPartCount: totalPlacedPartsAll,
            TotalPartsAreaSqM: Math.Round(totalPartsAreaMm2All / 1_000_000.0, 2),
            TotalSheetAreaSqM: Math.Round(totalSheetAreaMm2All / 1_000_000.0, 2),
            AverageUtilizationPercent: avgUtilPct,
            TotalCutLengthMeters: Math.Round(totalCutLengthMmAll / 1000.0, 2),
            ThicknessSummaries: thicknessSummaries,
            ScheduleRows: scheduleRows,
            Sheets: maps,
            UnplacedPanels: unplaced);
    }

    private static List<StripSheet> OptimizeForThickness(
        List<CutItem> items,
        double usableL,
        double usableW,
        LayoutCuttingOptions options)
    {
        var sortVariants = new Func<List<CutItem>, List<CutItem>>[]
        {
            list => [.. list.OrderByDescending(i => Math.Max(i.CutW, i.CutH)).ThenByDescending(i => Math.Min(i.CutW, i.CutH)).ThenBy(i => i.Panel.Position)],
            list => [.. list.OrderByDescending(i => i.CutW * i.CutH).ThenByDescending(i => Math.Max(i.CutW, i.CutH)).ThenBy(i => i.Panel.Position)],
            list => [.. list.OrderByDescending(i => Math.Min(i.CutW, i.CutH)).ThenByDescending(i => Math.Max(i.CutW, i.CutH)).ThenBy(i => i.Panel.Position)],
            list => [.. list.OrderByDescending(i => i.CutH).ThenByDescending(i => i.CutW).ThenBy(i => i.Panel.Position)],
            list => [.. list.OrderByDescending(i => i.CutW).ThenByDescending(i => i.CutH).ThenBy(i => i.Panel.Position)]
        };

        var primaryModes = new[] { PrimaryCutMode.Horizontal, PrimaryCutMode.Vertical };
        var stripOrientModes = new[] { StripOpenRule.ShortSideAsStripHeight, StripOpenRule.LongSideAsStripHeight };
        var columnOpenModes = new[] { ColumnOpenRule.MatchStripHeight, ColumnOpenRule.PreferWideStack };
        var expandModes = new[] { false, true };

        List<StripSheet>? best = null;
        CandidateScore bestScore = default;

        foreach (var sort in sortVariants)
        {
            var ordered = sort(items);
            foreach (var primary in primaryModes)
            {
                foreach (var openRule in stripOrientModes)
                {
                    foreach (var columnRule in columnOpenModes)
                    {
                        foreach (var allowLastStripExpansion in expandModes)
                        {
                            var sheets = PackStripGuillotine(
                                ordered,
                                usableL,
                                usableW,
                                options.KerfMm,
                                options.AllowRotation,
                                primary,
                                openRule,
                                columnRule,
                                allowLastStripExpansion);
                            var score = ScoreCandidate(sheets, usableL, usableW, options.KerfMm);
                            if (best is null || score.IsBetterThan(bestScore))
                            {
                                best = sheets;
                                bestScore = score;
                            }
                        }
                    }
                }
            }
        }

        return best ?? [];
    }

    private static List<StripSheet> PackStripGuillotine(
        List<CutItem> orderedItems,
        double usableL,
        double usableW,
        double kerf,
        bool allowRotation,
        PrimaryCutMode primaryMode,
        StripOpenRule openRule,
        ColumnOpenRule columnRule,
        bool allowLastStripExpansion)
    {
        // Work in normalized strip coordinates:
        //   StripSpan  = length along the strip (usableL for Horizontal, usableW for Vertical)
        //   SheetCross = axis perpendicular to strips (usableW for Horizontal, usableL for Vertical)
        var stripSpan = primaryMode == PrimaryCutMode.Horizontal ? usableL : usableW;
        var sheetCross = primaryMode == PrimaryCutMode.Horizontal ? usableW : usableL;

        var sheets = new List<StripSheet>();

        foreach (var item in orderedItems)
        {
            var placed = false;

            // 1. Best-fit search across existing sheets, strips, and columns (prefer filling earliest sheets).
            foreach (var sheet in sheets)
            {
                if (TryPlaceInExistingSheet(sheet, item, stripSpan, kerf, allowRotation, columnRule))
                {
                    placed = true;
                    break;
                }
            }

            if (placed) continue;

            // 2. Try opening a new strip on an existing sheet.
            foreach (var sheet in sheets)
            {
                if (TryOpenNewStrip(sheet, item, stripSpan, sheetCross, kerf, allowRotation, openRule))
                {
                    placed = true;
                    break;
                }
            }

            if (placed) continue;

            // 3. Before opening a new sheet, try expanding the last strip on an existing sheet
            //    into its remaining free cross margin so a column can stack one more part (pure 3-stage guillotine).
            if (allowLastStripExpansion)
            {
                foreach (var sheet in sheets)
                {
                    if (TryExpandLastStripColumn(sheet, item, kerf, allowRotation))
                    {
                        placed = true;
                        break;
                    }
                }

                if (placed) continue;
            }

            // 4. Open a fresh sheet and place the item in its first strip.
            var newSheet = new StripSheet(primaryMode, stripSpan, sheetCross);
            if (!TryOpenNewStrip(newSheet, item, stripSpan, sheetCross, kerf, allowRotation, openRule))
            {
                // Fallback: try opposite open rule so any valid item is guaranteed to fit on an empty sheet.
                var altRule = openRule == StripOpenRule.ShortSideAsStripHeight
                    ? StripOpenRule.LongSideAsStripHeight
                    : StripOpenRule.ShortSideAsStripHeight;
                TryOpenNewStrip(newSheet, item, stripSpan, sheetCross, kerf, allowRotation, altRule);
            }
            sheets.Add(newSheet);
        }

        return sheets;
    }

    private static bool TryPlaceInExistingSheet(
        StripSheet sheet,
        CutItem item,
        double stripSpan,
        double kerf,
        bool allowRotation,
        ColumnOpenRule columnRule)
    {
        // First try stacking inside an existing column (Stage 3) with best width fit.
        StripColumn? bestCol = null;
        OrientationChoice bestColChoice = default;
        var bestColWaste = double.PositiveInfinity;

        foreach (var strip in sheet.Strips)
        {
            foreach (var col in strip.Columns)
            {
                var usedCross = col.UsedCross;
                var availCross = strip.CrossSize - usedCross - (col.Items.Count > 0 ? kerf : 0.0);
                if (availCross <= Eps) continue;

                foreach (var choice in EnumerateOrientations(item, allowRotation, sheet.PrimaryMode))
                {
                    if (choice.SpanSize <= col.SpanSize + Eps && choice.CrossSize <= availCross + Eps)
                    {
                        var widthDiff = col.SpanSize - choice.SpanSize;
                        var heightLeft = availCross - choice.CrossSize;
                        var wasteScore = widthDiff * 1000.0 + heightLeft;
                        if (wasteScore < bestColWaste)
                        {
                            bestColWaste = wasteScore;
                            bestCol = col;
                            bestColChoice = choice;
                        }
                    }
                }
            }
        }

        if (bestCol is not null)
        {
            var localCross = bestCol.Items.Count > 0 ? bestCol.UsedCross + kerf : 0.0;
            bestCol.Items.Add(new PlacedStripItem(item, 0.0, localCross, bestColChoice.SpanSize, bestColChoice.CrossSize, bestColChoice.Rotated));
            bestCol.UsedCross = Round2(localCross + bestColChoice.CrossSize);
            return true;
        }

        // Next try opening a new column inside an existing strip (Stage 2) with best strip height match.
        Strip? bestStrip = null;
        OrientationChoice bestStripChoice = default;
        var bestStripWaste = double.PositiveInfinity;

        foreach (var strip in sheet.Strips)
        {
            var availSpan = stripSpan - strip.UsedSpan - (strip.Columns.Count > 0 ? kerf : 0.0);
            if (availSpan <= Eps) continue;

            foreach (var choice in EnumerateOrientations(item, allowRotation, sheet.PrimaryMode))
            {
                if (choice.SpanSize <= availSpan + Eps && choice.CrossSize <= strip.CrossSize + Eps)
                {
                    var crossSlack = strip.CrossSize - choice.CrossSize;
                    var spanSlack = availSpan - choice.SpanSize;
                    // Exact strip-height matches always win; otherwise either match the strip height tightly
                    // or open a wide low column so subsequent narrow parts can stack vertically in Stage 3.
                    var wasteScore = columnRule == ColumnOpenRule.MatchStripHeight || crossSlack <= Eps
                        ? crossSlack * 1000.0 + spanSlack * 0.1
                        : 1_000_000.0 + choice.CrossSize * 1000.0 - choice.SpanSize * 0.1;
                    if (wasteScore < bestStripWaste)
                    {
                        bestStripWaste = wasteScore;
                        bestStrip = strip;
                        bestStripChoice = choice;
                    }
                }
            }
        }

        if (bestStrip is not null)
        {
            var colOffsetSpan = bestStrip.Columns.Count > 0 ? bestStrip.UsedSpan + kerf : 0.0;
            var col = new StripColumn(Round2(colOffsetSpan), bestStripChoice.SpanSize);
            col.Items.Add(new PlacedStripItem(item, 0.0, 0.0, bestStripChoice.SpanSize, bestStripChoice.CrossSize, bestStripChoice.Rotated));
            col.UsedCross = bestStripChoice.CrossSize;
            bestStrip.Columns.Add(col);
            bestStrip.UsedSpan = Round2(colOffsetSpan + bestStripChoice.SpanSize);
            return true;
        }

        return false;
    }

    private static bool TryOpenNewStrip(
        StripSheet sheet,
        CutItem item,
        double stripSpan,
        double sheetCross,
        double kerf,
        bool allowRotation,
        StripOpenRule openRule)
    {
        var stripOffsetCross = sheet.Strips.Count > 0 ? sheet.UsedCross + kerf : 0.0;
        var availCross = sheetCross - stripOffsetCross;
        if (availCross <= Eps) return false;

        var fitting = EnumerateOrientations(item, allowRotation, sheet.PrimaryMode)
            .Where(c => c.SpanSize <= stripSpan + Eps && c.CrossSize <= availCross + Eps)
            .ToList();

        if (fitting.Count == 0) return false;

        var chosen = openRule == StripOpenRule.ShortSideAsStripHeight
            ? fitting.OrderBy(c => c.CrossSize).ThenBy(c => c.Rotated ? 1 : 0).First()
            : fitting.OrderByDescending(c => c.CrossSize).ThenBy(c => c.Rotated ? 1 : 0).First();

        var strip = new Strip(Round2(stripOffsetCross), chosen.CrossSize);
        var col = new StripColumn(0.0, chosen.SpanSize);
        col.Items.Add(new PlacedStripItem(item, 0.0, 0.0, chosen.SpanSize, chosen.CrossSize, chosen.Rotated));
        col.UsedCross = chosen.CrossSize;
        strip.Columns.Add(col);
        strip.UsedSpan = chosen.SpanSize;

        sheet.Strips.Add(strip);
        sheet.UsedCross = Round2(stripOffsetCross + chosen.CrossSize);
        return true;
    }

    private static bool TryExpandLastStripColumn(
        StripSheet sheet,
        CutItem item,
        double kerf,
        bool allowRotation)
    {
        if (sheet.Strips.Count == 0) return false;

        var strip = sheet.Strips[^1];
        var maxCross = sheet.SheetCross - strip.OffsetCross;
        if (maxCross <= strip.CrossSize + Eps) return false;

        StripColumn? bestCol = null;
        OrientationChoice bestChoice = default;
        var bestScore = double.PositiveInfinity;

        foreach (var col in strip.Columns)
        {
            var localCross = col.Items.Count > 0 ? col.UsedCross + kerf : 0.0;
            foreach (var choice in EnumerateOrientations(item, allowRotation, sheet.PrimaryMode))
            {
                var newColCross = localCross + choice.CrossSize;
                if (choice.SpanSize <= col.SpanSize + Eps && newColCross <= maxCross + Eps)
                {
                    var growth = Math.Max(0.0, newColCross - strip.CrossSize);
                    var widthDiff = col.SpanSize - choice.SpanSize;
                    var score = growth * 1000.0 + widthDiff * 10.0;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestCol = col;
                        bestChoice = choice;
                    }
                }
            }
        }

        if (bestCol is null) return false;

        var placeCross = bestCol.Items.Count > 0 ? bestCol.UsedCross + kerf : 0.0;
        bestCol.Items.Add(new PlacedStripItem(item, 0.0, placeCross, bestChoice.SpanSize, bestChoice.CrossSize, bestChoice.Rotated));
        bestCol.UsedCross = Round2(placeCross + bestChoice.CrossSize);
        if (bestCol.UsedCross > strip.CrossSize)
        {
            strip.CrossSize = bestCol.UsedCross;
            sheet.UsedCross = Round2(strip.OffsetCross + strip.CrossSize);
        }
        return true;
    }

    private static IEnumerable<OrientationChoice> EnumerateOrientations(
        CutItem item,
        bool allowRotation,
        PrimaryCutMode primaryMode)
    {
        // In sheet coordinates (X = horizontal sheet length, Y = vertical sheet width):
        //   rotated = false -> sheetX = CutW, sheetY = CutH
        //   rotated = true  -> sheetX = CutH, sheetY = CutW
        // In strip coordinates:
        //   Horizontal primary: Span = sheetX, Cross = sheetY
        //   Vertical primary:   Span = sheetY, Cross = sheetX
        if (primaryMode == PrimaryCutMode.Horizontal)
        {
            yield return new OrientationChoice(item.CutW, item.CutH, Rotated: false);
            if (allowRotation && Math.Abs(item.CutW - item.CutH) > Eps)
            {
                yield return new OrientationChoice(item.CutH, item.CutW, Rotated: true);
            }
        }
        else
        {
            yield return new OrientationChoice(item.CutH, item.CutW, Rotated: false);
            if (allowRotation && Math.Abs(item.CutW - item.CutH) > Eps)
            {
                yield return new OrientationChoice(item.CutW, item.CutH, Rotated: true);
            }
        }
    }

    private static CandidateScore ScoreCandidate(
        List<StripSheet> sheets,
        double usableL,
        double usableW,
        double kerf)
    {
        var count = sheets.Count;
        if (count == 0) return new CandidateScore(0, 0, 0);

        // Reward leaving the largest contiguous remainder on the last sheet (compact packing).
        var last = sheets[^1];
        var lastFreeCross = Math.Max(0.0, last.SheetCross - last.UsedCross - (last.Strips.Count > 0 ? kerf : 0.0));
        var lastMainOffcutArea = lastFreeCross * last.StripSpan;

        // Estimate internal guillotine cut length as tie-breaker.
        var totalCutsMm = 0.0;
        foreach (var s in sheets)
        {
            foreach (var strip in s.Strips)
            {
                totalCutsMm += s.StripSpan; // stage 1 cut
                foreach (var col in strip.Columns)
                {
                    totalCutsMm += strip.CrossSize; // stage 2 cut
                    if (col.Items.Count > 1)
                    {
                        totalCutsMm += (col.Items.Count - 1) * col.SpanSize;
                    }
                }
            }
        }

        return new CandidateScore(count, lastMainOffcutArea, totalCutsMm);
    }

    private static MaterializedSheet MaterializeSheet(
        StripSheet sheet,
        double thicknessMm,
        LayoutCuttingOptions options,
        double usableL,
        double usableW)
    {
        var trim = options.TrimMm;
        var kerf = options.KerfMm;
        var sheetL = options.SheetLengthMm;
        var sheetW = options.SheetWidthMm;
        var horizontal = sheet.PrimaryMode == PrimaryCutMode.Horizontal;

        var placements = new List<LayoutCuttingPlacementSpec>();
        var cuts = new List<LayoutCuttingCutLineSpec>();
        var stripDims = new List<LayoutCuttingStripDimensionSpec>();
        var offcuts = new List<LayoutCuttingOffcutSpec>();
        var totalCutLengthMm = 0.0;

        // Perimeter trim cuts (опиловка по 4 сторонам листа).
        if (trim > Eps)
        {
            AddCut(cuts, ref totalCutLengthMm, 0, "horizontal", 0, trim, sheetL, trim);
            AddCut(cuts, ref totalCutLengthMm, 0, "horizontal", 0, sheetW - trim, sheetL, sheetW - trim);
            AddCut(cuts, ref totalCutLengthMm, 0, "vertical", trim, 0, trim, sheetW);
            AddCut(cuts, ref totalCutLengthMm, 0, "vertical", sheetL - trim, 0, sheetL - trim, sheetW);
        }

        foreach (var strip in sheet.Strips)
        {
            stripDims.Add(new LayoutCuttingStripDimensionSpec(
                StartMm: Round2(trim + strip.OffsetCross),
                SizeMm: Round2(strip.CrossSize),
                IsOffcut: false));

            // Stage 1 cut at the far edge of the strip (if not flush with usable boundary).
            var stripEndCross = strip.OffsetCross + strip.CrossSize;
            if (stripEndCross < sheet.SheetCross - Eps)
            {
                var cutPos = trim + stripEndCross + kerf / 2.0;
                if (horizontal)
                {
                    AddCut(cuts, ref totalCutLengthMm, 1, "horizontal", trim, cutPos, sheetL - trim, cutPos);
                }
                else
                {
                    AddCut(cuts, ref totalCutLengthMm, 1, "vertical", cutPos, trim, cutPos, sheetW - trim);
                }
            }

            foreach (var col in strip.Columns)
            {
                var colEndSpan = col.OffsetSpan + col.SpanSize;
                if (colEndSpan < sheet.StripSpan - Eps)
                {
                    var cutSpanPos = trim + colEndSpan + kerf / 2.0;
                    var crossStart = trim + strip.OffsetCross;
                    var crossEnd = trim + stripEndCross;
                    if (horizontal)
                    {
                        AddCut(cuts, ref totalCutLengthMm, 2, "vertical", cutSpanPos, crossStart, cutSpanPos, crossEnd);
                    }
                    else
                    {
                        AddCut(cuts, ref totalCutLengthMm, 2, "horizontal", crossStart, cutSpanPos, crossEnd, cutSpanPos);
                    }
                }

                for (var idx = 0; idx < col.Items.Count; idx++)
                {
                    var placedItem = col.Items[idx];
                    var itemSpanStart = trim + col.OffsetSpan + placedItem.LocalSpan;
                    var itemCrossStart = trim + strip.OffsetCross + placedItem.LocalCross;

                    double xMm, yMm, wMm, hMm;
                    if (horizontal)
                    {
                        xMm = Round2(itemSpanStart);
                        yMm = Round2(itemCrossStart);
                        wMm = Round2(placedItem.SpanSize);
                        hMm = Round2(placedItem.CrossSize);
                    }
                    else
                    {
                        xMm = Round2(itemCrossStart);
                        yMm = Round2(itemSpanStart);
                        wMm = Round2(placedItem.CrossSize);
                        hMm = Round2(placedItem.SpanSize);
                    }

                    var p = placedItem.Item.Panel;
                    // Map panel edge banding onto the placed rectangle's 4 screen sides:
                    // Unrotated: bottom=Ш1(e1), top=Ш2(e2), left=В1(e3), right=В2(e4).
                    // Rotated 90° CW: top=В1(e3), right=Ш2(e2), bottom=В2(e4), left=Ш1(e1).
                    var edgeBottom = placedItem.Rotated ? p.Edge4Mm : p.Edge1Mm;
                    var edgeTop = placedItem.Rotated ? p.Edge3Mm : p.Edge2Mm;
                    var edgeLeft = placedItem.Rotated ? p.Edge1Mm : p.Edge3Mm;
                    var edgeRight = placedItem.Rotated ? p.Edge2Mm : p.Edge4Mm;

                    placements.Add(new LayoutCuttingPlacementSpec(
                        Position: p.Position,
                        Code: p.Code,
                        XMm: xMm,
                        YMm: yMm,
                        PlacedWidthMm: wMm,
                        PlacedHeightMm: hMm,
                        CutWidthMm: placedItem.Item.CutW,
                        CutHeightMm: placedItem.Item.CutH,
                        Rotated: placedItem.Rotated,
                        EdgeBottomMm: edgeBottom,
                        EdgeTopMm: edgeTop,
                        EdgeLeftMm: edgeLeft,
                        EdgeRightMm: edgeRight,
                        EdgeSummary: p.EdgeSummary));

                    // Stage 3 cut along the far cross edge of the item inside the column.
                    var itemEndCross = placedItem.LocalCross + placedItem.CrossSize;
                    if (itemEndCross < strip.CrossSize - Eps)
                    {
                        var cutCrossPos = trim + strip.OffsetCross + itemEndCross + kerf / 2.0;
                        var spanStart = trim + col.OffsetSpan;
                        var spanEnd = trim + colEndSpan;
                        if (horizontal)
                        {
                            AddCut(cuts, ref totalCutLengthMm, 3, "horizontal", spanStart, cutCrossPos, spanEnd, cutCrossPos);
                        }
                        else
                        {
                            AddCut(cuts, ref totalCutLengthMm, 3, "vertical", cutCrossPos, spanStart, cutCrossPos, spanEnd);
                        }
                    }

                    // Side trim cut if this item in a column is narrower than the column width.
                    if (placedItem.SpanSize < col.SpanSize - Eps)
                    {
                        var sideCutSpanPos = itemSpanStart + placedItem.SpanSize + kerf / 2.0;
                        var itemCrossEnd = itemCrossStart + placedItem.CrossSize;
                        if (horizontal)
                        {
                            AddCut(cuts, ref totalCutLengthMm, 3, "vertical", sideCutSpanPos, itemCrossStart, sideCutSpanPos, itemCrossEnd);
                        }
                        else
                        {
                            AddCut(cuts, ref totalCutLengthMm, 3, "horizontal", itemCrossStart, sideCutSpanPos, itemCrossEnd, sideCutSpanPos);
                        }

                        var sideOffSpan = col.SpanSize - placedItem.SpanSize - kerf;
                        if (sideOffSpan > Eps)
                        {
                            AddOffcut(offcuts, horizontal, itemSpanStart + placedItem.SpanSize + kerf, itemCrossStart, sideOffSpan, placedItem.CrossSize);
                        }
                    }
                }

                // Top-of-column offcut.
                var colRemCross = strip.CrossSize - col.UsedCross - kerf;
                if (colRemCross > Eps)
                {
                    AddOffcut(offcuts, horizontal, trim + col.OffsetSpan, trim + strip.OffsetCross + col.UsedCross + kerf, col.SpanSize, colRemCross);
                }
            }

            // End-of-strip offcut.
            var stripRemSpan = sheet.StripSpan - strip.UsedSpan - kerf;
            if (stripRemSpan > Eps)
            {
                AddOffcut(offcuts, horizontal, trim + strip.UsedSpan + kerf, trim + strip.OffsetCross, stripRemSpan, strip.CrossSize);
            }
        }

        // Main sheet remainder after the last strip.
        var mainRemCross = sheet.SheetCross - sheet.UsedCross - (sheet.Strips.Count > 0 ? kerf : 0.0);
        if (mainRemCross > Eps)
        {
            var remStart = trim + sheet.UsedCross + (sheet.Strips.Count > 0 ? kerf : 0.0);
            stripDims.Add(new LayoutCuttingStripDimensionSpec(
                StartMm: Round2(remStart),
                SizeMm: Round2(mainRemCross),
                IsOffcut: true));
            AddOffcut(offcuts, horizontal, trim, remStart, sheet.StripSpan, mainRemCross);
        }

        var primaryCutLabel = horizontal ? "horizontal" : "vertical";
        var sigBuilder = new StringBuilder();
        sigBuilder.Append(FormattableString.Invariant($"{thicknessMm:0.##}|{primaryCutLabel}|"));
        foreach (var pl in placements.OrderBy(p => p.YMm).ThenBy(p => p.XMm).ThenBy(p => p.Code, StringComparer.Ordinal))
        {
            sigBuilder.Append(FormattableString.Invariant(
                $"{pl.Code}:{pl.XMm:0.##},{pl.YMm:0.##},{pl.PlacedWidthMm:0.##},{pl.PlacedHeightMm:0.##},{(pl.Rotated ? 1 : 0)};"));
        }

        return new MaterializedSheet(
            PrimaryCut: primaryCutLabel,
            Signature: sigBuilder.ToString(),
            TotalCutLengthMm: Round2(totalCutLengthMm),
            Placements: placements,
            Cuts: cuts,
            StripDimensions: stripDims,
            Offcuts: offcuts);
    }

    private static void AddCut(
        List<LayoutCuttingCutLineSpec> cuts,
        ref double totalCutLengthMm,
        int stage,
        string orientation,
        double x1,
        double y1,
        double x2,
        double y2)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len <= Eps) return;

        totalCutLengthMm += len;
        cuts.Add(new LayoutCuttingCutLineSpec(
            Stage: stage,
            Orientation: orientation,
            X1Mm: Round2(x1),
            Y1Mm: Round2(y1),
            X2Mm: Round2(x2),
            Y2Mm: Round2(y2)));
    }

    private static void AddOffcut(
        List<LayoutCuttingOffcutSpec> offcuts,
        bool horizontal,
        double spanStart,
        double crossStart,
        double spanSize,
        double crossSize)
    {
        if (spanSize <= Eps || crossSize <= Eps) return;

        double x, y, w, h;
        if (horizontal)
        {
            x = Round2(spanStart);
            y = Round2(crossStart);
            w = Round2(spanSize);
            h = Round2(crossSize);
        }
        else
        {
            x = Round2(crossStart);
            y = Round2(spanStart);
            w = Round2(crossSize);
            h = Round2(spanSize);
        }

        var usable = w >= UsableOffcutMinSideMm && h >= UsableOffcutMinSideMm;
        offcuts.Add(new LayoutCuttingOffcutSpec(x, y, w, h, usable));
    }

    private static double Round2(double value) => Math.Round(value, 2);

    private static string FormatNum(double value) =>
        value.ToString("0.##", CultureInfo.GetCultureInfo("ru-RU"));

    private enum PrimaryCutMode
    {
        Horizontal,
        Vertical
    }

    private enum StripOpenRule
    {
        ShortSideAsStripHeight,
        LongSideAsStripHeight
    }

    private enum ColumnOpenRule
    {
        MatchStripHeight,
        PreferWideStack
    }

    private readonly record struct OrientationChoice(double SpanSize, double CrossSize, bool Rotated);

    private readonly record struct CandidateScore(int SheetCount, double LastSheetMainOffcutArea, double TotalCutLengthMm)
    {
        public bool IsBetterThan(CandidateScore other)
        {
            if (SheetCount != other.SheetCount) return SheetCount < other.SheetCount;
            if (Math.Abs(LastSheetMainOffcutArea - other.LastSheetMainOffcutArea) > 100.0)
            {
                return LastSheetMainOffcutArea > other.LastSheetMainOffcutArea;
            }
            return TotalCutLengthMm < other.TotalCutLengthMm;
        }
    }

    private sealed record CutItem(LayoutUniquePanelSpec Panel, double CutW, double CutH);

    private sealed class StripSheet(PrimaryCutMode primaryMode, double stripSpan, double sheetCross)
    {
        public PrimaryCutMode PrimaryMode { get; } = primaryMode;
        public double StripSpan { get; } = stripSpan;
        public double SheetCross { get; } = sheetCross;
        public double UsedCross { get; set; }
        public List<Strip> Strips { get; } = [];
    }

    private sealed class Strip(double offsetCross, double crossSize)
    {
        public double OffsetCross { get; } = offsetCross;
        public double CrossSize { get; set; } = crossSize;
        public double UsedSpan { get; set; }
        public List<StripColumn> Columns { get; } = [];
    }

    private sealed class StripColumn(double offsetSpan, double spanSize)
    {
        public double OffsetSpan { get; } = offsetSpan;
        public double SpanSize { get; } = spanSize;
        public double UsedCross { get; set; }
        public List<PlacedStripItem> Items { get; } = [];
    }

    private sealed record PlacedStripItem(
        CutItem Item,
        double LocalSpan,
        double LocalCross,
        double SpanSize,
        double CrossSize,
        bool Rotated);

    private sealed record MaterializedSheet(
        string PrimaryCut,
        string Signature,
        double TotalCutLengthMm,
        IReadOnlyList<LayoutCuttingPlacementSpec> Placements,
        IReadOnlyList<LayoutCuttingCutLineSpec> Cuts,
        IReadOnlyList<LayoutCuttingStripDimensionSpec> StripDimensions,
        IReadOnlyList<LayoutCuttingOffcutSpec> Offcuts);
}

public sealed record LayoutCuttingPlanSpec(
    [property: JsonPropertyName("options")] LayoutCuttingOptions Options,
    [property: JsonPropertyName("usable_length_mm")] double UsableLengthMm,
    [property: JsonPropertyName("usable_width_mm")] double UsableWidthMm,
    [property: JsonPropertyName("total_sheet_count")] int TotalSheetCount,
    [property: JsonPropertyName("total_map_count")] int TotalMapCount,
    [property: JsonPropertyName("total_placed_part_count")] int TotalPlacedPartCount,
    [property: JsonPropertyName("total_parts_area_sqm")] double TotalPartsAreaSqM,
    [property: JsonPropertyName("total_sheet_area_sqm")] double TotalSheetAreaSqM,
    [property: JsonPropertyName("average_utilization_percent")] double AverageUtilizationPercent,
    [property: JsonPropertyName("total_cut_length_meters")] double TotalCutLengthMeters,
    [property: JsonPropertyName("thickness_summaries")] IReadOnlyList<LayoutCuttingThicknessSummarySpec> ThicknessSummaries,
    [property: JsonPropertyName("schedule_rows")] IReadOnlyList<LayoutCuttingScheduleRowSpec> ScheduleRows,
    [property: JsonPropertyName("sheets")] IReadOnlyList<LayoutCuttingSheetSpec> Sheets,
    [property: JsonPropertyName("unplaced_panels")] IReadOnlyList<LayoutUnplacedPanelSpec> UnplacedPanels);

public sealed record LayoutCuttingThicknessSummarySpec(
    [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
    [property: JsonPropertyName("sheet_count")] int SheetCount,
    [property: JsonPropertyName("map_count")] int MapCount,
    [property: JsonPropertyName("part_count")] int PartCount,
    [property: JsonPropertyName("parts_area_sqm")] double PartsAreaSqM,
    [property: JsonPropertyName("total_sheet_area_sqm")] double TotalSheetAreaSqM,
    [property: JsonPropertyName("utilization_percent")] double UtilizationPercent,
    [property: JsonPropertyName("cut_length_meters")] double CutLengthMeters);

public sealed record LayoutCuttingScheduleRowSpec(
    [property: JsonPropertyName("position")] int Position,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("container_names")] IReadOnlyList<string> ContainerNames,
    [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
    [property: JsonPropertyName("width_mm")] double WidthMm,
    [property: JsonPropertyName("height_mm")] double HeightMm,
    [property: JsonPropertyName("cut_width_mm")] double CutWidthMm,
    [property: JsonPropertyName("cut_height_mm")] double CutHeightMm,
    [property: JsonPropertyName("edge1_mm")] double? Edge1Mm,
    [property: JsonPropertyName("edge2_mm")] double? Edge2Mm,
    [property: JsonPropertyName("edge3_mm")] double? Edge3Mm,
    [property: JsonPropertyName("edge4_mm")] double? Edge4Mm,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("hole_count")] int HoleCount,
    [property: JsonPropertyName("cutout_count")] int CutoutCount,
    [property: JsonPropertyName("map_numbers_label")] string MapNumbersLabel);

public sealed record LayoutCuttingSheetSpec(
    [property: JsonPropertyName("map_number")] int MapNumber,
    [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("sheet_range_label")] string SheetRangeLabel,
    [property: JsonPropertyName("primary_cut")] string PrimaryCut,
    [property: JsonPropertyName("part_count")] int PartCount,
    [property: JsonPropertyName("unique_part_count")] int UniquePartCount,
    [property: JsonPropertyName("utilization_percent")] double UtilizationPercent,
    [property: JsonPropertyName("parts_area_sqm")] double PartsAreaSqM,
    [property: JsonPropertyName("waste_area_sqm")] double WasteAreaSqM,
    [property: JsonPropertyName("cut_length_meters")] double CutLengthMeters,
    [property: JsonPropertyName("cut_count")] int CutCount,
    [property: JsonPropertyName("placements")] IReadOnlyList<LayoutCuttingPlacementSpec> Placements,
    [property: JsonPropertyName("cuts")] IReadOnlyList<LayoutCuttingCutLineSpec> Cuts,
    [property: JsonPropertyName("strip_dimensions")] IReadOnlyList<LayoutCuttingStripDimensionSpec> StripDimensions,
    [property: JsonPropertyName("offcuts")] IReadOnlyList<LayoutCuttingOffcutSpec> Offcuts,
    [property: JsonPropertyName("panel_rows")] IReadOnlyList<LayoutCuttingSheetPanelRowSpec> PanelRows);

public sealed record LayoutCuttingPlacementSpec(
    [property: JsonPropertyName("position")] int Position,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("x_mm")] double XMm,
    [property: JsonPropertyName("y_mm")] double YMm,
    [property: JsonPropertyName("placed_width_mm")] double PlacedWidthMm,
    [property: JsonPropertyName("placed_height_mm")] double PlacedHeightMm,
    [property: JsonPropertyName("cut_width_mm")] double CutWidthMm,
    [property: JsonPropertyName("cut_height_mm")] double CutHeightMm,
    [property: JsonPropertyName("rotated")] bool Rotated,
    [property: JsonPropertyName("edge_bottom_mm")] double? EdgeBottomMm,
    [property: JsonPropertyName("edge_top_mm")] double? EdgeTopMm,
    [property: JsonPropertyName("edge_left_mm")] double? EdgeLeftMm,
    [property: JsonPropertyName("edge_right_mm")] double? EdgeRightMm,
    [property: JsonPropertyName("edge_summary")] string EdgeSummary);

public sealed record LayoutCuttingCutLineSpec(
    [property: JsonPropertyName("stage")] int Stage,
    [property: JsonPropertyName("orientation")] string Orientation,
    [property: JsonPropertyName("x1_mm")] double X1Mm,
    [property: JsonPropertyName("y1_mm")] double Y1Mm,
    [property: JsonPropertyName("x2_mm")] double X2Mm,
    [property: JsonPropertyName("y2_mm")] double Y2Mm);

public sealed record LayoutCuttingStripDimensionSpec(
    [property: JsonPropertyName("start_mm")] double StartMm,
    [property: JsonPropertyName("size_mm")] double SizeMm,
    [property: JsonPropertyName("is_offcut")] bool IsOffcut);

public sealed record LayoutCuttingOffcutSpec(
    [property: JsonPropertyName("x_mm")] double XMm,
    [property: JsonPropertyName("y_mm")] double YMm,
    [property: JsonPropertyName("width_mm")] double WidthMm,
    [property: JsonPropertyName("height_mm")] double HeightMm,
    [property: JsonPropertyName("is_usable")] bool IsUsable);

public sealed record LayoutCuttingSheetPanelRowSpec(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("cut_width_mm")] double CutWidthMm,
    [property: JsonPropertyName("cut_height_mm")] double CutHeightMm,
    [property: JsonPropertyName("edge_summary")] string EdgeSummary,
    [property: JsonPropertyName("quantity_on_sheet")] int QuantityOnSheet);

public sealed record LayoutUnplacedPanelSpec(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("thickness_mm")] double ThicknessMm,
    [property: JsonPropertyName("cut_width_mm")] double CutWidthMm,
    [property: JsonPropertyName("cut_height_mm")] double CutHeightMm,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("reason")] string Reason);
