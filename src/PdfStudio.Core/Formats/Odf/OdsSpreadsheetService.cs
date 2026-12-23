using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static PdfStudio.Core.Formats.Odf.OdtXmlHelpers;

namespace PdfStudio.Core.Formats.Odf;

/// <summary>
/// Native OpenDocument Spreadsheet (.ods) reader/writer converting to and from <see cref="SpreadsheetWorkbookData"/>.
/// </summary>
public static partial class OdsSpreadsheetService
{
    public const string OdsMimeType = "application/vnd.oasis.opendocument.spreadsheet";
    private const int MaxRepeatedLimit = 1024;

    private sealed class OdsCellStyle
    {
        public bool? IsBold { get; set; }
        public bool? IsItalic { get; set; }
        public string? HorizontalAlignment { get; set; }
        public string? FillHex { get; set; }
        public string? FontColorHex { get; set; }
    }

    public static Task<SpreadsheetWorkbookData> LoadAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

            var contentXml = ReadXmlEntry(archive, "content.xml")
                ?? throw new InvalidDataException("ODS archive is missing content.xml.");

            var workbook = new SpreadsheetWorkbookData();
            var root = contentXml.Root;
            if (root is null) return workbook;

            var cellStyles = ReadCellStyles(root);
            var spreadsheetEl = root.Element(Office + "body")?.Element(Office + "spreadsheet");
            if (spreadsheetEl is null) return workbook;

            foreach (var tableEl in spreadsheetEl.Elements(Table + "table"))
            {
                ct.ThrowIfCancellationRequested();
                var sheet = new SpreadsheetSheetData
                {
                    Name = (string?)tableEl.Attribute(Table + "name") ?? $"Sheet{workbook.Sheets.Count + 1}"
                };

                var rowEls = tableEl.Elements(Table + "table-row").ToList();
                int maxCols = 1;

                foreach (var rowEl in rowEls)
                {
                    int rowRepeat = ParseRepeat(rowEl.Attribute(Table + "number-rows-repeated"));
                    var (values, metas, hasContent) = ParseRow(rowEl, cellStyles);

                    // Skip giant empty trailing row repeats emitted by LibreOffice/Calc (e.g., 1048576).
                    if (!hasContent && rowRepeat > 16) continue;
                    int safeRepeat = hasContent ? Math.Min(rowRepeat, MaxRepeatedLimit) : Math.Min(rowRepeat, 16);

                    for (int r = 0; r < safeRepeat; r++)
                    {
                        sheet.Rows.Add([.. values]);
                        sheet.CellMetadata.Add(metas.Select(m => m?.Clone()).ToList());
                    }
                    if (values.Count > maxCols) maxCols = values.Count;
                }

                // Trim trailing completely empty rows.
                while (sheet.Rows.Count > 1 && sheet.Rows[^1].All(string.IsNullOrEmpty))
                {
                    sheet.Rows.RemoveAt(sheet.Rows.Count - 1);
                    if (sheet.CellMetadata.Count > sheet.Rows.Count)
                        sheet.CellMetadata.RemoveAt(sheet.CellMetadata.Count - 1);
                }

                if (sheet.Rows.Count == 0)
                {
                    sheet.Rows.Add([""]);
                    sheet.CellMetadata.Add([null]);
                }

                for (int r = 0; r < sheet.Rows.Count; r++)
                {
                    while (sheet.Rows[r].Count < maxCols) sheet.Rows[r].Add(string.Empty);
                    while (sheet.CellMetadata[r].Count < maxCols) sheet.CellMetadata[r].Add(null);
                }

                workbook.Sheets.Add(sheet);
            }

            if (workbook.Sheets.Count == 0)
            {
                var empty = new SpreadsheetSheetData { Name = "Sheet1" };
                empty.Rows.Add([""]);
                empty.CellMetadata.Add([null]);
                workbook.Sheets.Add(empty);
            }

            return workbook;
        }, ct);
    }

    public static Task SaveAtomicAsync(string targetFilePath, SpreadsheetWorkbookData workbook, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            WriteOdfArchiveAtomic(targetFilePath, OdsMimeType, (archive, manifest) =>
            {
                var autoStyles = new List<XElement>();
                var styleIndex = new Dictionary<string, string>(StringComparer.Ordinal);
                var tables = new List<XElement>();

                foreach (var sheet in workbook.Sheets)
                {
                    ct.ThrowIfCancellationRequested();
                    var tEl = new XElement(Table + "table", new XAttribute(Table + "name", sheet.Name));
                    int cols = Math.Max(1, sheet.ColumnCount);
                    tEl.Add(new XElement(Table + "table-column", new XAttribute(Table + "number-columns-repeated", cols)));

                    for (int r = 0; r < sheet.Rows.Count; r++)
                    {
                        var rEl = new XElement(Table + "table-row");
                        var row = sheet.Rows[r];
                        for (int c = 0; c < row.Count; c++)
                        {
                            string val = row[c] ?? string.Empty;
                            var meta = sheet.GetCellMetadata(r, c);
                            string? styleName = RegisterCellStyle(autoStyles, styleIndex, meta);
                            var cEl = new XElement(Table + "table-cell");
                            if (styleName is not null) cEl.Add(new XAttribute(Table + "style-name", styleName));

                            if (!string.IsNullOrWhiteSpace(meta?.FormulaText))
                                cEl.Add(new XAttribute(Table + "formula", ExcelFormulaToOdf(meta.FormulaText)));

                            if (val.Length > 0 || !string.IsNullOrWhiteSpace(meta?.FormulaText))
                            {
                                string rawForNum = !string.IsNullOrWhiteSpace(meta?.OriginalRawValue) ? meta.OriginalRawValue : val;
                                if (double.TryParse(rawForNum, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
                                {
                                    cEl.Add(new XAttribute(Office + "value-type", "float"));
                                    cEl.Add(new XAttribute(Office + "value", num.ToString(CultureInfo.InvariantCulture)));
                                }
                                else if (bool.TryParse(val, out bool bVal))
                                {
                                    cEl.Add(new XAttribute(Office + "value-type", "boolean"));
                                    cEl.Add(new XAttribute(Office + "boolean-value", bVal ? "true" : "false"));
                                }
                                else
                                {
                                    cEl.Add(new XAttribute(Office + "value-type", "string"));
                                }
                                cEl.Add(new XElement(Text + "p", val));
                            }
                            rEl.Add(cEl);
                        }
                        tEl.Add(rEl);
                    }
                    tables.Add(tEl);
                }

                var contentDoc = new XDocument(
                    new XDeclaration("1.0", "UTF-8", null),
                    new XElement(Office + "document-content",
                        new XAttribute(XNamespace.Xmlns + "office", Office),
                        new XAttribute(XNamespace.Xmlns + "table", Table),
                        new XAttribute(XNamespace.Xmlns + "text", Text),
                        new XAttribute(XNamespace.Xmlns + "style", Style),
                        new XAttribute(XNamespace.Xmlns + "fo", Fo),
                        new XAttribute(XNamespace.Xmlns + "of", Of),
                        new XAttribute(Office + "version", "1.2"),
                        new XElement(Office + "automatic-styles", autoStyles),
                        new XElement(Office + "body",
                            new XElement(Office + "spreadsheet", tables))));

                var stylesDoc = new XDocument(
                    new XDeclaration("1.0", "UTF-8", null),
                    new XElement(Office + "document-styles",
                        new XAttribute(XNamespace.Xmlns + "office", Office),
                        new XAttribute(XNamespace.Xmlns + "style", Style),
                        new XAttribute(Office + "version", "1.2")));

                WriteXmlEntry(archive, "meta.xml", BuildMetaXml(Path.GetFileNameWithoutExtension(targetFilePath)));
                WriteXmlEntry(archive, "styles.xml", stylesDoc);
                WriteXmlEntry(archive, "content.xml", contentDoc);
                manifest.Add(("meta.xml", "text/xml"));
                manifest.Add(("styles.xml", "text/xml"));
                manifest.Add(("content.xml", "text/xml"));
            });
        }, ct);
    }

    private static Dictionary<string, OdsCellStyle> ReadCellStyles(XElement root)
    {
        var map = new Dictionary<string, OdsCellStyle>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in root.Descendants(Style + "style"))
        {
            string? name = (string?)el.Attribute(Style + "name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            var cs = new OdsCellStyle();
            if (el.Element(Style + "text-properties") is { } tp)
            {
                string? w = (string?)tp.Attribute(Fo + "font-weight");
                if (w is not null) cs.IsBold = w.Equals("bold", StringComparison.OrdinalIgnoreCase);
                string? fs = (string?)tp.Attribute(Fo + "font-style");
                if (fs is not null) cs.IsItalic = fs.Equals("italic", StringComparison.OrdinalIgnoreCase);
                cs.FontColorHex = NormalizeHex((string?)tp.Attribute(Fo + "color"));
            }
            if (el.Element(Style + "table-cell-properties") is { } tcp)
                cs.FillHex = NormalizeHex((string?)tcp.Attribute(Fo + "background-color"));
            if (el.Element(Style + "paragraph-properties") is { } pp)
            {
                cs.HorizontalAlignment = ((string?)pp.Attribute(Fo + "text-align"))?.ToLowerInvariant() switch
                {
                    "center" => "Center",
                    "end" or "right" => "Right",
                    "start" or "left" => "Left",
                    _ => null
                };
            }
            map[name] = cs;
        }
        return map;
    }

    private static (List<string> Values, List<SpreadsheetCellMetadata?> Metas, bool HasContent) ParseRow(
        XElement rowEl, Dictionary<string, OdsCellStyle> cellStyles)
    {
        var values = new List<string>();
        var metas = new List<SpreadsheetCellMetadata?>();
        bool anyContent = false;

        foreach (var cellEl in rowEl.Elements(Table + "table-cell"))
        {
            int rep = ParseRepeat(cellEl.Attribute(Table + "number-columns-repeated"));
            string valueType = ((string?)cellEl.Attribute(Office + "value-type") ?? string.Empty).ToLowerInvariant();
            string? formula = (string?)cellEl.Attribute(Table + "formula");
            string textVal = string.Join("\n", cellEl.Elements(Text + "p").Select(p => p.Value));
            string rawVal = valueType switch
            {
                "float" or "currency" or "percentage" => (string?)cellEl.Attribute(Office + "value") ?? textVal,
                "date" => (string?)cellEl.Attribute(Office + "date-value") ?? textVal,
                "boolean" => string.Equals((string?)cellEl.Attribute(Office + "boolean-value"), "true", StringComparison.OrdinalIgnoreCase) ? "TRUE" : "FALSE",
                _ => textVal
            };

            string display = !string.IsNullOrEmpty(textVal) ? textVal : rawVal;
            bool isCellNonEmpty = !string.IsNullOrEmpty(display) || !string.IsNullOrEmpty(formula);

            // Skip giant trailing empty column repeats (e.g., 16384 empty cells at row end).
            if (!isCellNonEmpty && rep > 16) continue;
            int safeRep = isCellNonEmpty ? Math.Min(rep, MaxRepeatedLimit) : Math.Min(rep, 64);

            OdsCellStyle? style = ((string?)cellEl.Attribute(Table + "style-name")) is { } sn && cellStyles.TryGetValue(sn, out var st) ? st : null;
            SpreadsheetCellMetadata? meta = null;
            if (isCellNonEmpty || style is not null)
            {
                meta = new SpreadsheetCellMetadata
                {
                    OriginalRawValue = rawVal,
                    LoadedDisplayValue = display,
                    FormulaText = formula is not null ? OdfFormulaToExcel(formula) : null,
                    IsDateFormatted = valueType == "date",
                    IsBold = style?.IsBold,
                    IsItalic = style?.IsItalic,
                    HorizontalAlignment = style?.HorizontalAlignment,
                    FillHex = style?.FillHex,
                    FontColorHex = style?.FontColorHex
                };
            }

            if (isCellNonEmpty) anyContent = true;
            for (int c = 0; c < safeRep; c++)
            {
                values.Add(display);
                metas.Add(meta?.Clone());
            }
        }

        while (values.Count > 0 && string.IsNullOrEmpty(values[^1]) && metas[^1]?.FormulaText is null)
        {
            values.RemoveAt(values.Count - 1);
            metas.RemoveAt(metas.Count - 1);
        }

        return (values, metas, anyContent);
    }

    private static string? RegisterCellStyle(List<XElement> autoStyles, Dictionary<string, string> index, SpreadsheetCellMetadata? meta)
    {
        if (meta is null) return null;
        if (meta.IsBold != true && meta.IsItalic != true &&
            string.IsNullOrWhiteSpace(meta.FillHex) && string.IsNullOrWhiteSpace(meta.FontColorHex) &&
            string.IsNullOrWhiteSpace(meta.HorizontalAlignment))
            return null;

        string key = $"{meta.IsBold}|{meta.IsItalic}|{meta.FillHex}|{meta.FontColorHex}|{meta.HorizontalAlignment}";
        if (index.TryGetValue(key, out string? existing)) return existing;
        string name = $"ce{index.Count + 1}";
        index[key] = name;

        autoStyles.Add(new XElement(Style + "style",
            new XAttribute(Style + "name", name),
            new XAttribute(Style + "family", "table-cell"),
            new XElement(Style + "table-cell-properties",
                string.IsNullOrWhiteSpace(meta.FillHex) ? null : new XAttribute(Fo + "background-color", meta.FillHex)),
            new XElement(Style + "paragraph-properties",
                string.IsNullOrWhiteSpace(meta.HorizontalAlignment) ? null : new XAttribute(Fo + "text-align", meta.HorizontalAlignment.ToLowerInvariant() switch
                {
                    "center" => "center",
                    "right" => "end",
                    _ => "start"
                })),
            new XElement(Style + "text-properties",
                meta.IsBold == true ? new XAttribute(Fo + "font-weight", "bold") : null,
                meta.IsItalic == true ? new XAttribute(Fo + "font-style", "italic") : null,
                string.IsNullOrWhiteSpace(meta.FontColorHex) ? null : new XAttribute(Fo + "color", meta.FontColorHex))));
        return name;
    }

    private static int ParseRepeat(XAttribute? attr) =>
        attr is not null && int.TryParse(attr.Value, out int n) && n > 0 ? n : 1;

    private static string OdfFormulaToExcel(string odf)
    {
        string expr = odf.Trim();
        if (expr.StartsWith("of:=", StringComparison.OrdinalIgnoreCase)) expr = expr[4..];
        else if (expr.StartsWith('=')) expr = expr[1..];
        // Replace [.A1:.B10] and [.A1] with A1:B10 and A1
        expr = OdfRangeRegex().Replace(expr, "$1:$2");
        expr = OdfCellRegex().Replace(expr, "$1");
        return expr.Replace(';', ',');
    }

    private static string ExcelFormulaToOdf(string excel)
    {
        string expr = excel.TrimStart('=');
        expr = ExcelRefOrRangeRegex().Replace(expr, m =>
            m.Groups[2].Success ? $"[.{m.Groups[1].Value}:.{m.Groups[2].Value}]" : $"[.{m.Groups[1].Value}]");
        return "of:=" + expr.Replace(',', ';');
    }

    [GeneratedRegex(@"\[(?:\.[^.:\]]*)?\.(\$?[A-Z]+\$?\d+):(?:\.[^.\]]*)?\.(\$?[A-Z]+\$?\d+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex OdfRangeRegex();

    [GeneratedRegex(@"\[(?:\.[^.\]]*)?\.(\$?[A-Z]+\$?\d+)\]", RegexOptions.IgnoreCase)]
    private static partial Regex OdfCellRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])(\$?[A-Z]+\$?\d+)(?::(\$?[A-Z]+\$?\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex ExcelRefOrRangeRegex();
}
