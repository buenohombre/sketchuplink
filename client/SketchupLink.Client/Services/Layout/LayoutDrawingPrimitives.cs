using System.Globalization;
using System.Text;

namespace SketchupLink.Client.Services.Layout;

/// <summary>
/// Shared palette, layer names, paper constants, text wrapping metrics, and formatting helpers
/// for the A4 landscape technical drawing composer.
/// </summary>
public static class LayoutStyle
{
    public const double MmPerInch = 25.4;
    public const double PageWMm = 297.0;
    public const double PageHMm = 210.0;
    public const double MarginMm = 10.0;
    public const double FrameWMm = PageWMm - 2.0 * MarginMm;
    public const double FrameHMm = PageHMm - 2.0 * MarginMm;
    public const double HeaderHMm = 12.0;

    public const string FontFamily = "Arial";

    // Layer keys
    public const string LayerFrame = "frame";
    public const string LayerDrawing = "drawing";
    public const string LayerModel = "model";
    public const string LayerDrilling = "drilling";
    public const string LayerAnnot = "annot";

    public static readonly IReadOnlyList<LayoutRenderLayer> DefaultLayers =
    [
        new(LayerFrame, "Рамка и штамп"),
        new(LayerDrawing, "Чертёж"),
        new(LayerModel, "3D Модель"),
        new(LayerDrilling, "Присадка"),
        new(LayerAnnot, "Размеры и таблицы")
    ];

    // Stroke patterns
    public const string PatternSolid = "solid";
    public const string PatternDash = "dash";

    // Text anchors
    public const string AnchorTopLeft = "top_left";
    public const string AnchorTopCenter = "top_center";
    public const string AnchorTopRight = "top_right";
    public const string AnchorCenterLeft = "center_left";
    public const string AnchorCenterCenter = "center_center";
    public const string AnchorCenterRight = "center_right";
    public const string AnchorBottomLeft = "bottom_left";
    public const string AnchorBottomCenter = "bottom_center";
    public const string AnchorBottomRight = "bottom_right";

    // Text alignments
    public const string AlignLeft = "left";
    public const string AlignCenter = "center";
    public const string AlignRight = "right";

    // Color palette (#RRGGBB)
    public const string ColorInk = "#0F172A";
    public const string ColorMuted = "#475569";
    public const string ColorBorder = "#94A3B8";
    public const string ColorGrid = "#CBD5E1";
    public const string ColorHeaderBg = "#F1F5F9";
    public const string ColorPanelBg = "#F8FAFC";
    public const string ColorStripDrilledBg = "#FFFBEB";
    public const string ColorWhite = "#FFFFFF";
    public const string ColorBadgeBg = "#0F172A";
    public const string ColorTableHeaderBg = "#E2E8F0";
    public const string ColorDim = "#334155";
    public const string ColorGuide = "#94A3B8";
    public const string ColorAxis = "#DC2626";

    public const string ColorEdgeThin = "#38BDF8";   // <= 0.6 mm
    public const string ColorEdgeMed = "#FACC15";    // <= 1.2 mm
    public const string ColorEdgeThick = "#F43F5E";  // > 1.2 mm

    public const string ColorFace5Stroke = "#0369A1";
    public const string ColorFace5Fill = "#E0F2FE";
    public const string ColorFace6Stroke = "#9333EA";
    public const string ColorFace6Fill = "#F3E8FF";
    public const string ColorEdgeHoleStroke = "#B45309";
    public const string ColorEdgeHoleFill = "#FEF3C7";
    public const string ColorCutoutStroke = "#BE185D";
    public const string ColorCutoutFill = "#FCE7F3";

    public const string ColorSheetBg = "#F1F5F9";
    public const string ColorTrimBg = "#E2E8F0";
    public const string ColorOffcutFill = "#E2E8F0";
    public const string ColorOffcutHatch = "#94A3B8";
    public const string ColorCutPrimary = "#DC2626";
    public const string ColorCutSecondary = "#2563EB";
    public const string ColorWarnBg = "#FEF2F2";
    public const string ColorWarnStroke = "#DC2626";
    public const string ColorEdgeThinBg = "#E0F2FE";
    public const string ColorEdgeMedBg = "#FEF9C3";
    public const string ColorEdgeThickBg = "#FFE4E6";

    private static readonly CultureInfo RuCulture = CultureInfo.GetCultureInfo("ru-RU");

    public static string EdgeColor(double thicknessMm) =>
        thicknessMm <= 0.6 ? ColorEdgeThin
        : thicknessMm <= 1.2 ? ColorEdgeMed
        : ColorEdgeThick;

    public static string EdgeCellBgColor(double thicknessMm) =>
        thicknessMm <= 0.6 ? ColorEdgeThinBg
        : thicknessMm <= 1.2 ? ColorEdgeMedBg
        : ColorEdgeThickBg;

    public static string FormatNum(double value)
    {
        var f = Math.Round(value, 2);
        if (Math.Abs(f - Math.Round(f)) < 0.005)
        {
            return ((long)Math.Round(f)).ToString(CultureInfo.InvariantCulture);
        }
        return f.ToString("0.##", RuCulture);
    }

    public static string PluralRu(int count, string form1, string form2, string form5)
    {
        var n = Math.Abs(count) % 100;
        var n1 = n % 10;
        if (n is >= 11 and <= 19) return form5;
        if (n1 == 1) return form1;
        if (n1 is >= 2 and <= 4) return form2;
        return form5;
    }

    public static double CharWidthMm(char ch, double fontSizePt)
    {
        var emMm = fontSizePt * MmPerInch / 72.0;
        var factor = ch switch
        {
            ' ' or '.' or ',' or ':' or ';' or '!' or 'i' or 'l' or 'I' or 'j' or 't' or 'f' or 'r'
                or '(' or ')' or '[' or ']' or '/' or '\\' or '|' or '-' or '·' => 0.34,
            'W' or 'M' or 'Ж' or 'Ш' or 'Щ' or 'Ю' or 'Ы' or 'М' or 'Ф' or 'Д'
                or 'ж' or 'ш' or 'щ' or 'ю' or 'ы' or 'м' or 'ф' or 'm' or 'w' or '—' or '…' => 0.82,
            >= 'A' and <= 'Z' => 0.70,
            >= 'А' and <= 'Я' => 0.70,
            'Ё' => 0.70,
            _ => 0.56
        };
        return emMm * factor;
    }

    public static double EstimateTextWidthMm(string? text, double fontSizePt)
    {
        if (string.IsNullOrEmpty(text)) return 0.0;
        var total = 0.0;
        foreach (var ch in text)
        {
            total += CharWidthMm(ch, fontSizePt);
        }
        return total;
    }

    public static string WrapText(string? str, double maxWidthMm, double fontSizePt)
    {
        if (string.IsNullOrEmpty(str)) return string.Empty;
        if (maxWidthMm <= 0) return str;

        var paragraphs = str.Split('\n');
        var result = new string[paragraphs.Length];
        for (var i = 0; i < paragraphs.Length; i++)
        {
            result[i] = WrapParagraph(paragraphs[i], maxWidthMm, fontSizePt);
        }
        return string.Join("\n", result);
    }

    public static string FormatContainerNamesMultiline(
        IReadOnlyList<string>? containerNames,
        double maxWidthMm,
        double fontSizePt)
    {
        var names = (containerNames ?? [])
            .Select(n => n.Trim())
            .Where(n => n.Length > 0)
            .ToArray();
        if (names.Length == 0) return "—";

        var joined = string.Join(", ", names);
        if (names.Length > 1 && EstimateTextWidthMm(joined, fontSizePt) > maxWidthMm)
        {
            return string.Join("\n", names.Select(n => WrapText(n, maxWidthMm, fontSizePt)));
        }
        return WrapText(joined, maxWidthMm, fontSizePt);
    }

    public static int LineCount(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 1;
        var count = 1;
        foreach (var ch in text)
        {
            if (ch == '\n') count++;
        }
        return count;
    }

    private static string WrapParagraph(string para, double maxWidthMm, double fontSizePt)
    {
        var stripped = para.Trim();
        if (stripped.Length == 0) return string.Empty;
        if (EstimateTextWidthMm(stripped, fontSizePt) <= maxWidthMm) return stripped;

        var words = stripped.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var lines = new List<string>();
        var current = string.Empty;

        foreach (var word in words)
        {
            if (current.Length == 0)
            {
                if (EstimateTextWidthMm(word, fontSizePt) <= maxWidthMm)
                {
                    current = word;
                }
                else
                {
                    var pieces = BreakLongWord(word, maxWidthMm, fontSizePt);
                    for (var i = 0; i < pieces.Count - 1; i++) lines.Add(pieces[i]);
                    current = pieces[^1];
                }
            }
            else
            {
                var candidate = $"{current} {word}";
                if (EstimateTextWidthMm(candidate, fontSizePt) <= maxWidthMm)
                {
                    current = candidate;
                }
                else
                {
                    lines.Add(current);
                    if (EstimateTextWidthMm(word, fontSizePt) <= maxWidthMm)
                    {
                        current = word;
                    }
                    else
                    {
                        var pieces = BreakLongWord(word, maxWidthMm, fontSizePt);
                        for (var i = 0; i < pieces.Count - 1; i++) lines.Add(pieces[i]);
                        current = pieces[^1];
                    }
                }
            }
        }

        if (current.Length > 0) lines.Add(current);
        return string.Join("\n", lines);
    }

    private static List<string> BreakLongWord(string word, double maxWidthMm, double fontSizePt)
    {
        var pieces = new List<string>();
        var startIdx = 0;

        while (startIdx < word.Length)
        {
            var curW = 0.0;
            var endIdx = startIdx;
            int? lastSoftBreak = null;

            while (endIdx < word.Length)
            {
                var ch = word[endIdx];
                var chW = CharWidthMm(ch, fontSizePt);
                if (endIdx > startIdx && curW + chW > maxWidthMm) break;

                curW += chW;
                endIdx++;
                if ((ch is '/' or '\\' or '-' or '_' or ',' or ';' or ':') && (endIdx - startIdx) >= 3)
                {
                    lastSoftBreak = endIdx;
                }
            }

            var splitAt = endIdx < word.Length && lastSoftBreak is { } sb && (sb - startIdx) >= (endIdx - startIdx) / 2
                ? sb
                : endIdx;
            pieces.Add(word[startIdx..splitAt]);
            startIdx = splitAt;
        }

        return pieces;
    }
}

/// <summary>
/// Accumulates declarative 2D drawing primitives for a single page (coordinates in mm).
/// </summary>
public sealed class LayoutPageCanvas(string name)
{
    private readonly List<LayoutRenderEntity> _entities = [];

    public string Name { get; } = name;

    public LayoutRenderPage Build() => new(Name, _entities);

    public void AddRect(
        string layer,
        double x,
        double y,
        double w,
        double h,
        string? strokeColor,
        double strokeWidth,
        string? fillColor,
        string pattern = LayoutStyle.PatternSolid)
    {
        _entities.Add(new LayoutRenderEntity
        {
            Kind = "rect",
            Layer = layer,
            X = R(x),
            Y = R(y),
            W = R(w),
            H = R(h),
            Stroke = strokeColor,
            StrokeWidth = strokeColor is not null && strokeWidth > 0 ? R(strokeWidth) : null,
            Fill = fillColor,
            Pattern = pattern == LayoutStyle.PatternSolid ? null : pattern
        });
    }

    public void AddCircle(
        string layer,
        double cx,
        double cy,
        double rMm,
        string? strokeColor,
        double strokeWidth,
        string? fillColor,
        string pattern = LayoutStyle.PatternSolid)
    {
        _entities.Add(new LayoutRenderEntity
        {
            Kind = "circle",
            Layer = layer,
            Cx = R(cx),
            Cy = R(cy),
            R = R(rMm),
            Stroke = strokeColor,
            StrokeWidth = strokeColor is not null && strokeWidth > 0 ? R(strokeWidth) : null,
            Fill = fillColor,
            Pattern = pattern == LayoutStyle.PatternSolid ? null : pattern
        });
    }

    public void AddLine(
        string layer,
        double x1,
        double y1,
        double x2,
        double y2,
        string strokeColor,
        double strokeWidth,
        string pattern = LayoutStyle.PatternSolid)
    {
        if (Math.Abs(x1 - x2) < 0.01 && Math.Abs(y1 - y2) < 0.01) return;

        _entities.Add(new LayoutRenderEntity
        {
            Kind = "line",
            Layer = layer,
            X1 = R(x1),
            Y1 = R(y1),
            X2 = R(x2),
            Y2 = R(y2),
            Stroke = strokeColor,
            StrokeWidth = R(strokeWidth),
            Pattern = pattern == LayoutStyle.PatternSolid ? null : pattern
        });
    }

    public void AddText(
        string layer,
        string text,
        double x,
        double y,
        string anchor,
        double size = 8.0,
        bool bold = false,
        string color = LayoutStyle.ColorInk,
        string align = LayoutStyle.AlignLeft)
    {
        _entities.Add(new LayoutRenderEntity
        {
            Kind = "text",
            Layer = layer,
            Text = text,
            X = R(x),
            Y = R(y),
            Anchor = anchor,
            Size = R(size),
            Bold = bold ? true : null,
            Color = color,
            Align = align == LayoutStyle.AlignLeft ? null : align
        });
    }

    public void AddTable(
        string layer,
        double x,
        double y,
        double w,
        double h,
        IReadOnlyList<double> colWidths,
        IReadOnlyList<double> rowHeights,
        IReadOnlyList<IReadOnlyList<LayoutRenderTableCell>> cells)
    {
        _entities.Add(new LayoutRenderEntity
        {
            Kind = "table",
            Layer = layer,
            X = R(x),
            Y = R(y),
            W = R(w),
            H = R(h),
            ColWidths = colWidths.Select(R).ToArray(),
            RowHeights = rowHeights.Select(R).ToArray(),
            Cells = cells
        });
    }

    public void AddViewport3d(
        string layer,
        double x,
        double y,
        double w,
        double h,
        string fallbackText,
        string fallbackLayer)
    {
        _entities.Add(new LayoutRenderEntity
        {
            Kind = "viewport_3d",
            Layer = layer,
            X = R(x),
            Y = R(y),
            W = R(w),
            H = R(h),
            FallbackText = fallbackText,
            FallbackLayer = fallbackLayer
        });
    }

    public void DrawPageFrame(
        string title,
        string generatedAt,
        int pageNum,
        int totalPages,
        string? badgeText = null)
    {
        AddRect(LayoutStyle.LayerFrame, LayoutStyle.MarginMm, LayoutStyle.MarginMm,
            LayoutStyle.FrameWMm, LayoutStyle.FrameHMm,
            LayoutStyle.ColorInk, 0.75, null);

        AddRect(LayoutStyle.LayerFrame, LayoutStyle.MarginMm, LayoutStyle.MarginMm,
            LayoutStyle.FrameWMm, LayoutStyle.HeaderHMm,
            LayoutStyle.ColorInk, 0.75, LayoutStyle.ColorHeaderBg);

        var meta = $"{generatedAt}  |  Лист {pageNum} / {totalPages}";
        var metaRightX = LayoutStyle.PageWMm - LayoutStyle.MarginMm - 3.5;
        var metaEstW = LayoutStyle.EstimateTextWidthMm(meta, 7.5) * 1.08;
        var titleLeftX = LayoutStyle.MarginMm + 3.5;
        var titleRightLimit = metaRightX - metaEstW - 4.0;

        if (!string.IsNullOrEmpty(badgeText))
        {
            const double bw = 38.0;
            var bh = LayoutStyle.HeaderHMm - 3.6;
            var defaultBx = LayoutStyle.PageWMm - LayoutStyle.MarginMm - 82.0;
            var bx = Math.Min(defaultBx, metaRightX - metaEstW - 3.5 - bw);
            var by = LayoutStyle.MarginMm + 1.8;
            AddRect(LayoutStyle.LayerFrame, bx, by, bw, bh,
                LayoutStyle.ColorBadgeBg, 0.5, LayoutStyle.ColorBadgeBg);
            AddText(LayoutStyle.LayerFrame, badgeText, bx + bw / 2.0, by + bh / 2.0,
                LayoutStyle.AnchorCenterCenter, size: 9.0, bold: true,
                color: LayoutStyle.ColorWhite, align: LayoutStyle.AlignCenter);
            titleRightLimit = Math.Min(titleRightLimit, bx - 3.5);
        }

        var maxTitleW = Math.Max(titleRightLimit - titleLeftX, 40.0);
        var (fittedTitle, titleFontSize) = FitHeaderTitle(title, maxTitleW);
        AddText(LayoutStyle.LayerFrame, fittedTitle,
            titleLeftX, LayoutStyle.MarginMm + LayoutStyle.HeaderHMm / 2.0,
            LayoutStyle.AnchorCenterLeft, size: titleFontSize, bold: true, color: LayoutStyle.ColorInk);

        AddText(LayoutStyle.LayerFrame, meta,
            metaRightX,
            LayoutStyle.MarginMm + LayoutStyle.HeaderHMm / 2.0,
            LayoutStyle.AnchorCenterRight, size: 7.5, bold: false,
            color: LayoutStyle.ColorMuted, align: LayoutStyle.AlignRight);
    }

    private static (string Text, double FontSize) FitHeaderTitle(string title, double maxWidthMm)
    {
        // Bold Arial is slightly wider than regular metrics; apply a conservative 1.12 safety factor.
        const double boldFactor = 1.12;
        double[] singleLineSizes = [10.0, 9.5, 9.0, 8.5, 8.0, 7.5];
        foreach (var sz in singleLineSizes)
        {
            if (LayoutStyle.EstimateTextWidthMm(title, sz) * boldFactor <= maxWidthMm)
            {
                return (title, sz);
            }
        }

        const double twoLineSize = 7.0;
        var wrappedLines = LayoutStyle.WrapText(title, maxWidthMm / boldFactor, twoLineSize).Split('\n');
        if (wrappedLines.Length <= 2)
        {
            return (string.Join("\n", wrappedLines), twoLineSize);
        }

        var line1 = wrappedLines[0];
        var rest = string.Join(" ", wrappedLines.Skip(1));
        var ellipsisW = LayoutStyle.EstimateTextWidthMm("…", twoLineSize) * boldFactor;
        var line2Limit = Math.Max(maxWidthMm - ellipsisW, 10.0);
        var cur = rest;
        while (cur.Length > 1 && LayoutStyle.EstimateTextWidthMm(cur, twoLineSize) * boldFactor > line2Limit)
        {
            cur = cur[..^1];
        }
        return ($"{line1}\n{cur.TrimEnd()}…", twoLineSize);
    }

    public void DrawCrosshair(string layer, double cx, double cy, double armMm, string color)
    {
        AddLine(layer, cx - armMm, cy, cx + armMm, cy, color, 0.35);
        AddLine(layer, cx, cy - armMm, cx, cy + armMm, color, 0.35);
    }

    public void DrawEdgeBandStroke(string layer, double? edgeMm, double x1, double y1, double x2, double y2)
    {
        if (edgeMm is not { } v || v <= 0) return;
        var widthPt = v > 1.2 ? 2.4 : 1.7;
        AddLine(layer, x1, y1, x2, y2, LayoutStyle.EdgeColor(v), widthPt);
    }

    public void DrawHorizontalDimension(
        string layer,
        double x1,
        double x2,
        double dimY,
        double extStartY,
        string label)
    {
        AddLine(layer, x1, extStartY, x1, dimY + 1.5, LayoutStyle.ColorDim, 0.45);
        AddLine(layer, x2, extStartY, x2, dimY + 1.5, LayoutStyle.ColorDim, 0.45);
        AddLine(layer, x1, dimY, x2, dimY, LayoutStyle.ColorDim, 0.55);
        AddLine(layer, x1 - 1.2, dimY + 1.2, x1 + 1.2, dimY - 1.2, LayoutStyle.ColorDim, 0.8);
        AddLine(layer, x2 - 1.2, dimY + 1.2, x2 + 1.2, dimY - 1.2, LayoutStyle.ColorDim, 0.8);
        AddText(layer, label, (x1 + x2) / 2.0, dimY - 1.0,
            LayoutStyle.AnchorBottomCenter, size: 7.5, bold: true,
            color: LayoutStyle.ColorInk, align: LayoutStyle.AlignCenter);
    }

    public void DrawVerticalDimension(
        string layer,
        double y1,
        double y2,
        double dimX,
        double extStartX,
        string label)
    {
        AddLine(layer, extStartX, y1, dimX - 1.5, y1, LayoutStyle.ColorDim, 0.45);
        AddLine(layer, extStartX, y2, dimX - 1.5, y2, LayoutStyle.ColorDim, 0.45);
        AddLine(layer, dimX, y1, dimX, y2, LayoutStyle.ColorDim, 0.55);
        AddLine(layer, dimX - 1.2, y1 + 1.2, dimX + 1.2, y1 - 1.2, LayoutStyle.ColorDim, 0.8);
        AddLine(layer, dimX - 1.2, y2 + 1.2, dimX + 1.2, y2 - 1.2, LayoutStyle.ColorDim, 0.8);
        AddText(layer, label, dimX - 1.2, (y1 + y2) / 2.0,
            LayoutStyle.AnchorCenterRight, size: 7.2, bold: true,
            color: LayoutStyle.ColorInk, align: LayoutStyle.AlignRight);
    }

    private static double R(double v) => Math.Round(v, 3);
}
