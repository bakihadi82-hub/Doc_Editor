using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace PdfStudio.Core.Formats;

/// <summary>
/// Helpers for reading and appending OpenXML spreadsheet cell formatting (bold, italic, alignment,
/// fill color, font color, and custom number formats) without disturbing untouched StyleIndex entries.
/// </summary>
internal static class SpreadsheetXlsxStyles
{
    public static void PopulateMetadataVisualStyles(
        SpreadsheetCellMetadata meta,
        Stylesheet? stylesheet,
        uint? styleIndex)
    {
        if (stylesheet is null || styleIndex is not uint idx) return;
        var cellFormats = stylesheet.CellFormats?.Elements<CellFormat>().ToList();
        if (cellFormats is null || idx >= cellFormats.Count) return;

        var cf = cellFormats[(int)idx];
        if (cf.FontId?.Value is uint fId && stylesheet.Fonts?.Elements<Font>().ElementAtOrDefault((int)fId) is { } font)
        {
            if (font.Bold is not null) meta.IsBold = font.Bold.Val?.Value ?? true;
            if (font.Italic is not null) meta.IsItalic = font.Italic.Val?.Value ?? true;
            if (font.Color?.Rgb?.Value is { Length: >= 6 } rgb) meta.FontColorHex = ToHex6(rgb);
        }

        if (cf.FillId?.Value is uint fillId && stylesheet.Fills?.Elements<Fill>().ElementAtOrDefault((int)fillId) is { } fill)
        {
            var pf = fill.PatternFill;
            if (pf?.PatternType?.Value == PatternValues.Solid && pf.ForegroundColor?.Rgb?.Value is { Length: >= 6 } bg)
            {
                meta.FillHex = ToHex6(bg);
            }
        }

        if (cf.Alignment?.Horizontal?.Value is { } hAlign)
        {
            if (hAlign == HorizontalAlignmentValues.Center) meta.HorizontalAlignment = "Center";
            else if (hAlign == HorizontalAlignmentValues.Right) meta.HorizontalAlignment = "Right";
            else if (hAlign == HorizontalAlignmentValues.Left) meta.HorizontalAlignment = "Left";
        }
    }

    public static uint ApplyOrCreateStyleIndex(WorkbookPart wbPart, SpreadsheetCellMetadata meta)
    {
        var stylesPart = wbPart.WorkbookStylesPart ?? wbPart.AddNewPart<WorkbookStylesPart>();
        var stylesheet = stylesPart.Stylesheet ??= CreateBaseStylesheet();
        stylesheet.Fonts ??= new Fonts(new Font());
        stylesheet.Fills ??= new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 }));
        stylesheet.Borders ??= new Borders(new Border());
        stylesheet.CellFormats ??= new CellFormats(new CellFormat());

        var font = new Font();
        if (meta.IsBold == true) font.AppendChild(new Bold());
        if (meta.IsItalic == true) font.AppendChild(new Italic());
        if (!string.IsNullOrWhiteSpace(meta.FontColorHex))
            font.AppendChild(new Color { Rgb = ToArgbHex(meta.FontColorHex) });
        stylesheet.Fonts.AppendChild(font);
        uint fontId = (uint)(stylesheet.Fonts.Elements<Font>().Count() - 1);
        stylesheet.Fonts.Count = fontId + 1;

        uint fillId = 0;
        if (!string.IsNullOrWhiteSpace(meta.FillHex))
        {
            var fill = new Fill(new PatternFill(new ForegroundColor { Rgb = ToArgbHex(meta.FillHex) })
            {
                PatternType = PatternValues.Solid
            });
            stylesheet.Fills.AppendChild(fill);
            fillId = (uint)(stylesheet.Fills.Elements<Fill>().Count() - 1);
            stylesheet.Fills.Count = fillId + 1;
        }

        uint numFmtId = meta.CustomNumberFormat?.ToLowerInvariant() switch
        {
            "number" => 4u,   // #,##0.00
            "currency" => 7u, // $#,##0.00
            "percent" => 10u, // 0.00%
            _ => meta.NumberFormatId ?? 0u
        };

        var cf = new CellFormat
        {
            FontId = fontId,
            FillId = fillId,
            BorderId = 0u,
            NumberFormatId = numFmtId,
            ApplyFont = true,
            ApplyFill = fillId > 0,
            ApplyNumberFormat = numFmtId > 0
        };

        if (!string.IsNullOrWhiteSpace(meta.HorizontalAlignment))
        {
            cf.ApplyAlignment = true;
            cf.Alignment = new Alignment
            {
                Horizontal = meta.HorizontalAlignment.ToLowerInvariant() switch
                {
                    "center" => HorizontalAlignmentValues.Center,
                    "right" => HorizontalAlignmentValues.Right,
                    _ => HorizontalAlignmentValues.Left
                }
            };
        }

        stylesheet.CellFormats.AppendChild(cf);
        uint cfIdx = (uint)(stylesheet.CellFormats.Elements<CellFormat>().Count() - 1);
        stylesheet.CellFormats.Count = cfIdx + 1;
        stylesheet.Save();
        return cfIdx;
    }

    public static Stylesheet CreateBaseStylesheet() => new(
        new Fonts(new Font()),
        new Fills(
            new Fill(new PatternFill { PatternType = PatternValues.None }),
            new Fill(new PatternFill { PatternType = PatternValues.Gray125 })),
        new Borders(new Border()),
        new CellFormats(new CellFormat()));

    public static void ApplyFreezeTopRow(Worksheet worksheet, bool freezeTopRow)
    {
        var existing = worksheet.GetFirstChild<SheetViews>();
        if (!freezeTopRow) return;

        existing?.Remove();
        var pane = new Pane
        {
            VerticalSplit = 1D,
            TopLeftCell = "A2",
            ActivePane = PaneValues.BottomLeft,
            State = PaneStateValues.Frozen
        };
        var sheetView = new SheetView(pane) { WorkbookViewId = 0U };
        var sheetViews = new SheetViews(sheetView);
        worksheet.InsertAt(sheetViews, 0);
    }

    private static string ToHex6(string rgb)
    {
        string clean = rgb.Trim().TrimStart('#');
        if (clean.Length == 8) clean = clean[2..];
        return "#" + clean.ToUpperInvariant();
    }

    private static HexBinaryValue ToArgbHex(string hex)
    {
        string clean = hex.Trim().TrimStart('#').ToUpperInvariant();
        if (clean.Length == 6) clean = "FF" + clean;
        return new HexBinaryValue(clean);
    }
}
