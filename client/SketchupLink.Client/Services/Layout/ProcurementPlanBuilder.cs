namespace SketchupLink.Client.Services.Layout;

public sealed record ProcurementItem(
    string Category,
    string Name,
    string Unit,
    string Net,
    string Buy,
    string Note);

public sealed record ProcurementData(
    IReadOnlyList<ProcurementItem> Items,
    IReadOnlyList<string> Notes);

/// <summary>
/// Pure business calculation for the furniture procurement bill of materials
/// (Ведомость материалов и фурнитуры): fasteners (Rastex 15, dowels), edge banding,
/// sheet material (synced with actual cutting maps), System 32 notes, and drill bit summary.
/// </summary>
public static class ProcurementPlanBuilder
{
    private const double StandardSheetAreaSqM = 5.796; // 2800 x 2070 mm

    public static ProcurementData Build(LayoutDrawingSpec spec)
    {
        var camHoles = 0;
        var camDia = 15.0;
        var edgeBoreHoles = 0;
        var edgeBoreDia = 8.0;
        var boltHoles = 0;
        var boltDia = 5.0;

        var dowelsByDia = new SortedDictionary<double, DowelAccum>();
        var sys32Count = 0;
        var sys32Dias = new HashSet<double>();
        var customByKey = new SortedDictionary<(double Dia, double Depth), int>();
        var drillsByDia = new SortedDictionary<double, int>();

        var edgesByKey = new SortedDictionary<(double EdgeT, double PanelT), EdgeAccum>();
        var sheetsByThickness = new SortedDictionary<double, SheetAccum>();

        foreach (var panel in spec.UniquePanels)
        {
            var qty = Math.Max(panel.Quantity, 1);
            var wMm = panel.WidthMm;
            var hMm = panel.HeightMm;
            var tMm = Math.Round(panel.ThicknessMm, 2);

            if (!sheetsByThickness.TryGetValue(tMm, out var sheet))
            {
                sheet = new SheetAccum();
                sheetsByThickness[tMm] = sheet;
            }
            sheet.AreaSqM += (wMm * hMm / 1_000_000.0) * qty;
            sheet.PanelCount += qty;

            (double? EdgeVal, double SpanMm)[] edgeSpans =
            [
                (panel.Edge1Mm, wMm),
                (panel.Edge2Mm, wMm),
                (panel.Edge3Mm, hMm),
                (panel.Edge4Mm, hMm)
            ];
            foreach (var (edgeVal, spanMm) in edgeSpans)
            {
                if (edgeVal is not { } ev || ev <= 0 || spanMm <= 0) continue;
                var et = Math.Round(ev, 2);
                var key = (et, tMm);
                if (!edgesByKey.TryGetValue(key, out var entry))
                {
                    entry = new EdgeAccum();
                    edgesByKey[key] = entry;
                }
                entry.LengthMm += spanMm * qty;
                entry.EdgeCount += qty;
            }

            foreach (var hole in panel.Holes)
            {
                var kind = (hole.Kind ?? string.Empty).Trim().ToLowerInvariant();
                var dia = Math.Round(hole.DiameterMm, 2);
                var depth = Math.Round(hole.DepthMm, 2);
                var isEdge = hole.FaceNumber is >= 1 and <= 4;

                if (dia > 0)
                {
                    drillsByDia[dia] = drillsByDia.GetValueOrDefault(dia) + qty;
                }

                switch (kind)
                {
                    case "rastex_cam" or "rastex":
                        camHoles += qty;
                        if (dia > 0) camDia = dia;
                        break;
                    case "rastex_edge":
                        edgeBoreHoles += qty;
                        if (dia > 0) edgeBoreDia = dia;
                        break;
                    case "rastex_bolt":
                        boltHoles += qty;
                        if (dia > 0) boltDia = dia;
                        break;
                    case "dowel":
                    {
                        var dKey = dia > 0 ? dia : 8.0;
                        if (!dowelsByDia.TryGetValue(dKey, out var dInfo))
                        {
                            dInfo = new DowelAccum();
                            dowelsByDia[dKey] = dInfo;
                        }
                        if (isEdge)
                        {
                            dInfo.EdgeCount += qty;
                            dInfo.MaxEdgeDepth = Math.Max(dInfo.MaxEdgeDepth, depth);
                        }
                        else
                        {
                            dInfo.FaceCount += qty;
                            dInfo.MaxFaceDepth = Math.Max(dInfo.MaxFaceDepth, depth);
                        }
                        break;
                    }
                    case "system32":
                        sys32Count += qty;
                        if (dia > 0) sys32Dias.Add(dia);
                        break;
                    default:
                    {
                        var cKey = (dia, depth);
                        customByKey[cKey] = customByKey.GetValueOrDefault(cKey) + qty;
                        break;
                    }
                }
            }
        }

        var items = new List<ProcurementItem>();

        // 1. Fasteners & hardware (Крепёж)
        if (camHoles > 0 || edgeBoreHoles > 0)
        {
            var net = camHoles > 0 ? camHoles : edgeBoreHoles;
            var buy = HardwareBuyQty(net);
            var note = camHoles > 0 && edgeBoreHoles > 0 && camHoles == edgeBoreHoles
                ? $"чашек Ø{LayoutStyle.FormatNum(camDia)}: {camHoles}, торц. ввод Ø{LayoutStyle.FormatNum(edgeBoreDia)}: {edgeBoreHoles}"
                : camHoles > 0 && edgeBoreHoles > 0
                    ? $"чашек: {camHoles}, торц. ввод: {edgeBoreHoles} (проверьте парность)"
                    : camHoles > 0
                        ? $"по отв. под чашку Ø{LayoutStyle.FormatNum(camDia)}: {camHoles}"
                        : $"по торцевым вводам Ø{LayoutStyle.FormatNum(edgeBoreDia)}: {edgeBoreHoles}";
            items.Add(new ProcurementItem(
                "Крепёж",
                $"Эксцентрик (чашка) Hettich Rastex 15 (Ø{LayoutStyle.FormatNum(camDia)} мм)",
                "шт.",
                net.ToString(),
                buy.ToString(),
                note));
        }

        if (boltHoles > 0 || camHoles > 0 || edgeBoreHoles > 0)
        {
            var net = boltHoles > 0 ? boltHoles : camHoles > 0 ? camHoles : edgeBoreHoles;
            var buy = HardwareBuyQty(net);
            var note = boltHoles > 0 && camHoles > 0 && boltHoles != camHoles
                ? $"отв. под шток: {boltHoles}, чашек: {camHoles} (проверьте парность)"
                : boltHoles > 0
                    ? $"дюбель DU 321 (отв. под шток Ø{LayoutStyle.FormatNum(boltDia)}: {boltHoles})"
                    : "по числу чашек Rastex (отв. под шток в выборке: 0)";
            items.Add(new ProcurementItem(
                "Крепёж",
                $"Шток (дюбель) Hettich Rastex 15 (под Ø{LayoutStyle.FormatNum(boltDia)} мм)",
                "шт.",
                net.ToString(),
                buy.ToString(),
                note));
        }

        foreach (var (dia, info) in dowelsByDia)
        {
            var net = Math.Max(info.EdgeCount, info.FaceCount);
            if (net <= 0) continue;

            var buy = HardwareBuyQty(net);
            var recLen = RecommendedDowelLengthMm(info.MaxEdgeDepth, info.MaxFaceDepth);
            var name = recLen is { } len
                ? $"Шкант деревянный Ø{LayoutStyle.FormatNum(dia)}×{len} мм"
                : $"Шкант деревянный Ø{LayoutStyle.FormatNum(dia)} мм";
            string note;
            if (info.EdgeCount > 0 && info.FaceCount > 0)
            {
                var baseNote = $"отв. торец: {info.EdgeCount}, пласть: {info.FaceCount} (гл. {LayoutStyle.FormatNum(info.MaxEdgeDepth)}+{LayoutStyle.FormatNum(info.MaxFaceDepth)} мм)";
                note = info.EdgeCount != info.FaceCount ? $"{baseNote} — проверьте парность" : baseNote;
            }
            else if (info.EdgeCount > 0)
            {
                note = $"по торцевым отв.: {info.EdgeCount} (гл. {LayoutStyle.FormatNum(info.MaxEdgeDepth)} мм)";
            }
            else
            {
                note = $"по пластевым отв.: {info.FaceCount} (гл. {LayoutStyle.FormatNum(info.MaxFaceDepth)} мм)";
            }
            items.Add(new ProcurementItem("Крепёж", name, "шт.", net.ToString(), buy.ToString(), note));
        }

        // 2. Edge banding (Кромка)
        foreach (var ((edgeT, panelT), info) in edgesByKey)
        {
            var meters = Math.Round(info.LengthMm / 1000.0, 2);
            if (meters <= 0) continue;

            var buyMeters = Math.Max((int)Math.Ceiling(meters * 1.15), 1);
            var bandW = RecommendedEdgeBandWidthMm(panelT);
            items.Add(new ProcurementItem(
                "Кромка",
                $"Кромка ПВХ {LayoutStyle.FormatNum(edgeT)} мм (плита {LayoutStyle.FormatNum(panelT)} мм, шир. {bandW} мм)",
                "м",
                LayoutStyle.FormatNum(meters),
                buyMeters.ToString(),
                $"запас +15% с округлением вверх ({info.EdgeCount} {LayoutStyle.PluralRu(info.EdgeCount, "торец", "торца", "торцов")})"));
        }

        // 3. Sheet material (Плита)
        var cuttingByT = new Dictionary<double, LayoutCuttingThicknessSummarySpec>();
        if (spec.CuttingPlan?.ThicknessSummaries is { } summaries)
        {
            foreach (var ts in summaries)
            {
                cuttingByT[Math.Round(ts.ThicknessMm, 2)] = ts;
            }
        }
        var cutOpts = spec.CuttingPlan?.Options;
        var sheetFmt = cutOpts is not null
            ? $"{LayoutStyle.FormatNum(cutOpts.SheetLengthMm)}×{LayoutStyle.FormatNum(cutOpts.SheetWidthMm)}"
            : "2800×2070";

        foreach (var (panelT, info) in sheetsByThickness)
        {
            var area = Math.Round(info.AreaSqM, 2);
            double buyArea;
            string note;
            if (cuttingByT.TryGetValue(panelT, out var cutSummary) && cutSummary.SheetCount > 0)
            {
                var sheets = cutSummary.SheetCount;
                buyArea = Math.Round(cutSummary.TotalSheetAreaSqM, 2);
                var util = LayoutStyle.FormatNum(cutSummary.UtilizationPercent);
                note = $"{sheets} {LayoutStyle.PluralRu(sheets, "лист", "листа", "листов")} {sheetFmt} по картам раскроя (КИМ {util}%, {info.PanelCount} {LayoutStyle.PluralRu(info.PanelCount, "деталь", "детали", "деталей")})";
            }
            else
            {
                buyArea = Math.Round(area * 1.15, 2);
                var sheets = Math.Max((int)Math.Ceiling(buyArea / StandardSheetAreaSqM), 1);
                note = $"{info.PanelCount} {LayoutStyle.PluralRu(info.PanelCount, "деталь", "детали", "деталей")}, +15% раскрой (~{sheets} {LayoutStyle.PluralRu(sheets, "лист", "листа", "листов")} {sheetFmt})";
            }

            items.Add(new ProcurementItem(
                "Плита",
                $"Плитный материал (ЛДСП / МДФ) {LayoutStyle.FormatNum(panelT)} мм",
                "м²",
                LayoutStyle.FormatNum(area),
                LayoutStyle.FormatNum(buyArea),
                note));
        }

        var sheetNote = cuttingByT.Count > 0
            ? "плита — по фактическим картам раскроя (см. далее)"
            : "плита +15% на раскрой";
        var notes = new List<string>
        {
            $"Расчёт «К закупке»: крепёж и шканты +10% (мин. +2 шт.), кромка +15% вверх до целого метра, {sheetNote}."
        };

        if (sys32Count > 0)
        {
            var diasLabel = sys32Dias.Count > 0
                ? string.Join(", ", sys32Dias.OrderBy(d => d).Select(d => $"Ø{LayoutStyle.FormatNum(d)} мм"))
                : "Ø5 мм";
            notes.Add($"Перфорация «Система 32» ({diasLabel}): {sys32Count} отв. — полкодержатели докупаются по числу съёмных полок (4 шт. на полку).");
        }

        if (customByKey.Count > 0)
        {
            var customParts = customByKey.Select(kvp =>
                $"Ø{LayoutStyle.FormatNum(kvp.Key.Dia)}×{LayoutStyle.FormatNum(kvp.Key.Depth)} мм — {kvp.Value} отв.");
            notes.Add($"Прочие отверстия (без автоподбора крепежа): {string.Join("; ", customParts)}.");
        }

        if (drillsByDia.Count > 0)
        {
            var drillsParts = drillsByDia.Select(kvp =>
                $"Ø{LayoutStyle.FormatNum(kvp.Key)} мм ({kvp.Value} отв.)");
            notes.Add($"Необходимые свёрла по всему изделию: {string.Join(", ", drillsParts)}.");
        }

        return new ProcurementData(items, notes);
    }

    private static int HardwareBuyQty(int net) =>
        net <= 0 ? 0 : net + Math.Max(2, (int)Math.Ceiling(net * 0.10));

    private static int? RecommendedDowelLengthMm(double edgeDepth, double faceDepth)
    {
        if (edgeDepth <= 0 || faceDepth <= 0) return null;
        var maxLen = edgeDepth + faceDepth - 2.0;
        int[] standards = [25, 30, 35, 40, 45, 50];
        int? best = null;
        foreach (var len in standards)
        {
            if (len <= maxLen) best = len;
        }
        return best;
    }

    private static string RecommendedEdgeBandWidthMm(double panelThicknessMm) =>
        panelThicknessMm <= 16.0 ? "19"
        : panelThicknessMm <= 19.0 ? "22"
        : panelThicknessMm <= 22.0 ? "26"
        : panelThicknessMm <= 26.0 ? "28"
        : panelThicknessMm <= 32.0 ? "35"
        : LayoutStyle.FormatNum(panelThicknessMm + 3.0);

    private sealed class DowelAccum
    {
        public int EdgeCount;
        public int FaceCount;
        public double MaxEdgeDepth;
        public double MaxFaceDepth;
    }

    private sealed class EdgeAccum
    {
        public double LengthMm;
        public int EdgeCount;
    }

    private sealed class SheetAccum
    {
        public double AreaSqM;
        public int PanelCount;
    }
}
