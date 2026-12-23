using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using PdfStudio.Core.Documents.Flow;
using static PdfStudio.Core.Formats.Odf.OdtXmlHelpers;

namespace PdfStudio.Core.Formats.Odf;

/// <summary>
/// Native OpenDocument Text (.odt) reader/writer converting directly to and from <see cref="FlowDocument"/>.
/// </summary>
public static class OdtDocumentService
{
    public const string OdtMimeType = "application/vnd.oasis.opendocument.text";

    private sealed class OdtStyleInfo
    {
        public string? ParentStyle { get; set; }
        public string? FontFamily { get; set; }
        public double? FontSizePt { get; set; }
        public bool? IsBold { get; set; }
        public bool? IsItalic { get; set; }
        public FlowUnderlineStyle? Underline { get; set; }
        public bool? IsStrikethrough { get; set; }
        public bool? IsSuperscript { get; set; }
        public bool? IsSubscript { get; set; }
        public string? ForegroundHex { get; set; }
        public string? BackgroundHex { get; set; }
        public FlowTextAlignment? Alignment { get; set; }
        public double? SpaceBeforePt { get; set; }
        public double? SpaceAfterPt { get; set; }
        public double? LeftIndentPt { get; set; }
        public double? RightIndentPt { get; set; }
        public double? FirstLineIndentPt { get; set; }
        public double? LineSpacing { get; set; }
        public bool? BreakBeforePage { get; set; }
        public string? CellBgHex { get; set; }
        public double? ColumnWidthPt { get; set; }
    }

    public static Task<FlowDocument> LoadAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

            var doc = new FlowDocument();
            var styles = new Dictionary<string, OdtStyleInfo>(StringComparer.OrdinalIgnoreCase);
            var listIsNumbered = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            var stylesXml = ReadXmlEntry(archive, "styles.xml");
            if (stylesXml?.Root is { } sRoot)
            {
                CollectStyles(sRoot, styles, listIsNumbered);
                ParsePageLayout(sRoot, doc.PageSettings);
            }

            var contentXml = ReadXmlEntry(archive, "content.xml")
                ?? throw new InvalidDataException("ODT archive is missing content.xml.");
            if (contentXml.Root is { } cRoot)
            {
                CollectStyles(cRoot, styles, listIsNumbered);
                var textBody = cRoot.Element(Office + "body")?.Element(Office + "text");
                if (textBody is not null)
                {
                    ParseElements(textBody.Elements(), doc.Blocks, archive, styles, listIsNumbered, listLevel: -1, listKind: FlowListKind.None, ct);
                }
            }

            if (doc.Blocks.Count == 0)
                doc.Blocks.Add(new FlowParagraphBlock());

            doc.BaselinePageSettings = doc.PageSettings.Clone();
            return doc;
        }, ct);
    }

    public static Task SaveAtomicAsync(string targetFilePath, FlowDocument document, CancellationToken ct = default)
        => OdtDocumentWriter.SaveAtomicAsync(targetFilePath, document, ct);

    private static void CollectStyles(XElement root, Dictionary<string, OdtStyleInfo> styles, Dictionary<string, bool> listKinds)
    {
        foreach (var el in root.Descendants(Style + "style"))
        {
            string? name = (string?)el.Attribute(Style + "name");
            if (string.IsNullOrWhiteSpace(name)) continue;

            var info = new OdtStyleInfo
            {
                ParentStyle = (string?)el.Attribute(Style + "parent-style-name")
            };

            if (el.Element(Style + "text-properties") is { } tp)
            {
                info.FontFamily = (string?)tp.Attribute(Style + "font-name") ?? (string?)tp.Attribute(Fo + "font-family");
                info.FontFamily = info.FontFamily?.Trim('\'', '"');
                info.FontSizePt = ParseLengthPt((string?)tp.Attribute(Fo + "font-size"));
                string? weight = (string?)tp.Attribute(Fo + "font-weight");
                if (weight is not null) info.IsBold = weight.Equals("bold", StringComparison.OrdinalIgnoreCase) || weight is "700" or "800" or "900";
                string? fStyle = (string?)tp.Attribute(Fo + "font-style");
                if (fStyle is not null) info.IsItalic = fStyle.Equals("italic", StringComparison.OrdinalIgnoreCase) || fStyle.Equals("oblique", StringComparison.OrdinalIgnoreCase);
                string? ulStyle = (string?)tp.Attribute(Style + "text-underline-style");
                if (ulStyle is not null)
                {
                    info.Underline = ulStyle.ToLowerInvariant() switch
                    {
                        "none" => FlowUnderlineStyle.None,
                        "dotted" => FlowUnderlineStyle.Dotted,
                        "dash" or "dashed" => FlowUnderlineStyle.Dashed,
                        _ => (string?)tp.Attribute(Style + "text-underline-type") == "double"
                            ? FlowUnderlineStyle.Double
                            : FlowUnderlineStyle.Single
                    };
                }
                string? strike = (string?)tp.Attribute(Style + "text-line-through-style");
                if (strike is not null) info.IsStrikethrough = !strike.Equals("none", StringComparison.OrdinalIgnoreCase);
                string? pos = (string?)tp.Attribute(Style + "text-position");
                if (pos is not null)
                {
                    if (pos.StartsWith("super", StringComparison.OrdinalIgnoreCase)) info.IsSuperscript = true;
                    else if (pos.StartsWith("sub", StringComparison.OrdinalIgnoreCase)) info.IsSubscript = true;
                }
                info.ForegroundHex = NormalizeHex((string?)tp.Attribute(Fo + "color"));
                info.BackgroundHex = NormalizeHex((string?)tp.Attribute(Fo + "background-color"));
            }

            if (el.Element(Style + "paragraph-properties") is { } pp)
            {
                string? align = (string?)pp.Attribute(Fo + "text-align");
                if (align is not null)
                {
                    info.Alignment = align.ToLowerInvariant() switch
                    {
                        "center" => FlowTextAlignment.Center,
                        "end" or "right" => FlowTextAlignment.Right,
                        "justify" => FlowTextAlignment.Justify,
                        _ => FlowTextAlignment.Left
                    };
                }
                info.SpaceBeforePt = ParseLengthPt((string?)pp.Attribute(Fo + "margin-top"));
                info.SpaceAfterPt = ParseLengthPt((string?)pp.Attribute(Fo + "margin-bottom"));
                info.LeftIndentPt = ParseLengthPt((string?)pp.Attribute(Fo + "margin-left"));
                info.RightIndentPt = ParseLengthPt((string?)pp.Attribute(Fo + "margin-right"));
                info.FirstLineIndentPt = ParseLengthPt((string?)pp.Attribute(Fo + "text-indent"));
                string? lh = (string?)pp.Attribute(Fo + "line-height");
                if (lh is not null && lh.EndsWith('%') &&
                    double.TryParse(lh[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
                {
                    info.LineSpacing = Math.Clamp(pct / 100.0, 0.8, 3.0);
                }
                if (string.Equals((string?)pp.Attribute(Fo + "break-before"), "page", StringComparison.OrdinalIgnoreCase))
                    info.BreakBeforePage = true;
            }

            if (el.Element(Style + "table-cell-properties") is { } tcp)
                info.CellBgHex = NormalizeHex((string?)tcp.Attribute(Fo + "background-color"));
            if (el.Element(Style + "table-column-properties") is { } tcolp)
                info.ColumnWidthPt = ParseLengthPt((string?)tcolp.Attribute(Style + "column-width"));

            styles[name] = info;
        }

        foreach (var ls in root.Descendants(Text + "list-style"))
        {
            string? name = (string?)ls.Attribute(Style + "name");
            if (string.IsNullOrWhiteSpace(name)) continue;
            bool numbered = ls.Element(Text + "list-level-style-number") is not null;
            listKinds[name] = numbered;
        }
    }

    private static void ParsePageLayout(XElement stylesRoot, FlowPageSettings page)
    {
        var plProps = stylesRoot.Descendants(Style + "page-layout-properties").FirstOrDefault();
        if (plProps is not null)
        {
            double? w = ParseLengthPt((string?)plProps.Attribute(Fo + "page-width"));
            double? h = ParseLengthPt((string?)plProps.Attribute(Fo + "page-height"));
            if (w is > 72 && h is > 72)
            {
                page.PaperSize = PaperSizePreset.Custom;
                page.CustomWidthPt = Math.Min(w.Value, h.Value);
                page.CustomHeightPt = Math.Max(w.Value, h.Value);
                page.Orientation = w.Value > h.Value ? PageOrientation.Landscape : PageOrientation.Portrait;
                if (Math.Abs(page.CustomWidthPt - 612) < 3 && Math.Abs(page.CustomHeightPt - 792) < 3)
                    page.PaperSize = PaperSizePreset.Letter;
                else if (Math.Abs(page.CustomWidthPt - 595.28) < 3 && Math.Abs(page.CustomHeightPt - 841.89) < 3)
                    page.PaperSize = PaperSizePreset.A4;
                else if (Math.Abs(page.CustomWidthPt - 612) < 3 && Math.Abs(page.CustomHeightPt - 1008) < 3)
                    page.PaperSize = PaperSizePreset.Legal;
            }
            if (ParseLengthPt((string?)plProps.Attribute(Fo + "margin-top")) is double mt) page.MarginTopPt = mt;
            if (ParseLengthPt((string?)plProps.Attribute(Fo + "margin-bottom")) is double mb) page.MarginBottomPt = mb;
            if (ParseLengthPt((string?)plProps.Attribute(Fo + "margin-left")) is double ml) page.MarginLeftPt = ml;
            if (ParseLengthPt((string?)plProps.Attribute(Fo + "margin-right")) is double mr) page.MarginRightPt = mr;
        }

        var master = stylesRoot.Descendants(Style + "master-page").FirstOrDefault();
        if (master is not null)
        {
            var hdr = master.Element(Style + "header");
            if (hdr is not null) page.HeaderText = string.Join(" ", hdr.Descendants(Text + "p").Select(p => p.Value.Trim())).Trim();
            var ftr = master.Element(Style + "footer");
            if (ftr is not null)
            {
                page.ShowPageNumbers = ftr.Descendants(Text + "page-number").Any();
                page.FooterText = string.Join(" ", ftr.Descendants(Text + "p").Select(p => ExtractFooterStaticText(p))).Trim();
            }
        }
    }

    private static string ExtractFooterStaticText(XElement p)
    {
        var sb = new StringBuilder();
        foreach (var node in p.Nodes())
        {
            if (node is XText xt) sb.Append(xt.Value);
            else if (node is XElement xe && xe.Name != Text + "page-number" && xe.Name != Text + "page-count")
                sb.Append(xe.Value);
        }
        return sb.ToString().Trim();
    }

    private static OdtStyleInfo ResolveMergedStyle(string? name, Dictionary<string, OdtStyleInfo> styles)
    {
        var merged = new OdtStyleInfo();
        var chain = new List<OdtStyleInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? cur = name;
        while (!string.IsNullOrWhiteSpace(cur) && seen.Add(cur) && styles.TryGetValue(cur, out var info))
        {
            chain.Add(info);
            cur = info.ParentStyle;
        }
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var s = chain[i];
            merged.FontFamily = s.FontFamily ?? merged.FontFamily;
            merged.FontSizePt = s.FontSizePt ?? merged.FontSizePt;
            merged.IsBold = s.IsBold ?? merged.IsBold;
            merged.IsItalic = s.IsItalic ?? merged.IsItalic;
            merged.Underline = s.Underline ?? merged.Underline;
            merged.IsStrikethrough = s.IsStrikethrough ?? merged.IsStrikethrough;
            merged.IsSuperscript = s.IsSuperscript ?? merged.IsSuperscript;
            merged.IsSubscript = s.IsSubscript ?? merged.IsSubscript;
            merged.ForegroundHex = s.ForegroundHex ?? merged.ForegroundHex;
            merged.BackgroundHex = s.BackgroundHex ?? merged.BackgroundHex;
            merged.Alignment = s.Alignment ?? merged.Alignment;
            merged.SpaceBeforePt = s.SpaceBeforePt ?? merged.SpaceBeforePt;
            merged.SpaceAfterPt = s.SpaceAfterPt ?? merged.SpaceAfterPt;
            merged.LeftIndentPt = s.LeftIndentPt ?? merged.LeftIndentPt;
            merged.RightIndentPt = s.RightIndentPt ?? merged.RightIndentPt;
            merged.FirstLineIndentPt = s.FirstLineIndentPt ?? merged.FirstLineIndentPt;
            merged.LineSpacing = s.LineSpacing ?? merged.LineSpacing;
            merged.BreakBeforePage = s.BreakBeforePage ?? merged.BreakBeforePage;
            merged.CellBgHex = s.CellBgHex ?? merged.CellBgHex;
            merged.ColumnWidthPt = s.ColumnWidthPt ?? merged.ColumnWidthPt;
        }
        return merged;
    }

    private static void ParseElements(
        IEnumerable<XElement> elements,
        List<FlowBlock> target,
        ZipArchive archive,
        Dictionary<string, OdtStyleInfo> styles,
        Dictionary<string, bool> listKinds,
        int listLevel,
        FlowListKind listKind,
        CancellationToken ct)
    {
        foreach (var el in elements)
        {
            ct.ThrowIfCancellationRequested();
            if (el.Name == Text + "p" || el.Name == Text + "h")
            {
                string? styleName = (string?)el.Attribute(Text + "style-name");
                var pStyle = ResolveMergedStyle(styleName, styles);
                if (pStyle.BreakBeforePage == true && target.Count > 0)
                    target.Add(new FlowPageBreakBlock());

                var p = new FlowParagraphBlock
                {
                    StyleId = el.Name == Text + "h"
                        ? MapHeadingLevel((string?)el.Attribute(Text + "outline-level"))
                        : MapNamedStyle(styleName, styles),
                    Alignment = pStyle.Alignment ?? FlowTextAlignment.Left,
                    SpaceBeforePt = pStyle.SpaceBeforePt ?? 0,
                    SpaceAfterPt = pStyle.SpaceAfterPt ?? 6,
                    LeftIndentPt = pStyle.LeftIndentPt ?? 0,
                    RightIndentPt = pStyle.RightIndentPt ?? 0,
                    FirstLineIndentPt = pStyle.FirstLineIndentPt ?? 0,
                    LineSpacing = pStyle.LineSpacing ?? 1.15,
                    ListKind = listLevel >= 0 ? listKind : FlowListKind.None,
                    ListLevel = Math.Clamp(listLevel, 0, 5)
                };

                var extractedImages = new List<FlowImageBlock>();
                ReadInlineNodes(el.Nodes(), pStyle, null, p.Runs, extractedImages, archive, styles);
                p.MergeAdjacentRuns();

                if (p.Runs.Count > 0 || extractedImages.Count == 0)
                    target.Add(p);
                target.AddRange(extractedImages);
            }
            else if (el.Name == Text + "list")
            {
                string? lsName = (string?)el.Attribute(Text + "style-name");
                var nextKind = lsName is not null && listKinds.TryGetValue(lsName, out bool isNum)
                    ? (isNum ? FlowListKind.Numbered : FlowListKind.Bullet)
                    : (listKind != FlowListKind.None ? listKind : FlowListKind.Bullet);
                int nextLevel = Math.Clamp(listLevel + 1, 0, 5);
                foreach (var li in el.Elements(Text + "list-item"))
                {
                    ParseElements(li.Elements(), target, archive, styles, listKinds, nextLevel, nextKind, ct);
                }
            }
            else if (el.Name == Table + "table")
            {
                var table = ParseTable(el, archive, styles, ct);
                if (table.Rows.Count > 0) target.Add(table);
            }
        }
    }

    private static void ReadInlineNodes(
        IEnumerable<XNode> nodes,
        OdtStyleInfo inherited,
        string? hyperlinkUri,
        List<FlowRun> runs,
        List<FlowImageBlock> images,
        ZipArchive archive,
        Dictionary<string, OdtStyleInfo> styles)
    {
        foreach (var node in nodes)
        {
            if (node is XText xt)
            {
                if (!string.IsNullOrEmpty(xt.Value))
                    runs.Add(BuildRun(xt.Value, inherited, hyperlinkUri));
            }
            else if (node is XElement xe)
            {
                if (xe.Name == Text + "span")
                {
                    var spanStyle = MergeOverlay(inherited, ResolveMergedStyle((string?)xe.Attribute(Text + "style-name"), styles));
                    ReadInlineNodes(xe.Nodes(), spanStyle, hyperlinkUri, runs, images, archive, styles);
                }
                else if (xe.Name == Text + "a")
                {
                    string? href = (string?)xe.Attribute(Xlink + "href");
                    ReadInlineNodes(xe.Nodes(), inherited, href, runs, images, archive, styles);
                }
                else if (xe.Name == Text + "s")
                {
                    int c = int.TryParse((string?)xe.Attribute(Text + "c"), out int n) ? Math.Clamp(n, 1, 200) : 1;
                    runs.Add(BuildRun(new string(' ', c), inherited, hyperlinkUri));
                }
                else if (xe.Name == Text + "tab")
                {
                    runs.Add(BuildRun("\t", inherited, hyperlinkUri));
                }
                else if (xe.Name == Text + "line-break")
                {
                    runs.Add(BuildRun("\n", inherited, hyperlinkUri));
                }
                else if (xe.Name == Draw + "frame")
                {
                    var imgEl = xe.Element(Draw + "image");
                    string? href = (string?)imgEl?.Attribute(Xlink + "href");
                    if (!string.IsNullOrWhiteSpace(href))
                    {
                        var entry = archive.GetEntry(href.TrimStart('/'));
                        if (entry is not null)
                        {
                            using var ms = new MemoryStream();
                            using var es = entry.Open();
                            es.CopyTo(ms);
                            images.Add(new FlowImageBlock
                            {
                                ImageBytes = ms.ToArray(),
                                MimeType = ExtensionToMimeType(href),
                                WidthPt = ParseLengthPt((string?)xe.Attribute(SvgNs + "width")) ?? 240,
                                HeightPt = ParseLengthPt((string?)xe.Attribute(SvgNs + "height")) ?? 160,
                                AltText = xe.Element(SvgNs + "title")?.Value ?? string.Empty
                            });
                        }
                    }
                }
                else
                {
                    ReadInlineNodes(xe.Nodes(), inherited, hyperlinkUri, runs, images, archive, styles);
                }
            }
        }
    }

    private static FlowTableBlock ParseTable(XElement tableEl, ZipArchive archive, Dictionary<string, OdtStyleInfo> styles, CancellationToken ct)
    {
        var table = new FlowTableBlock();
        foreach (var col in tableEl.Elements(Table + "table-column"))
        {
            var colStyle = ResolveMergedStyle((string?)col.Attribute(Table + "style-name"), styles);
            int rep = int.TryParse((string?)col.Attribute(Table + "number-columns-repeated"), out int r) ? Math.Clamp(r, 1, 64) : 1;
            double w = colStyle.ColumnWidthPt ?? 120.0;
            for (int i = 0; i < rep; i++) table.ColumnWidthsPt.Add(w);
        }

        foreach (var rowEl in tableEl.Elements(Table + "table-row"))
        {
            ct.ThrowIfCancellationRequested();
            var row = new FlowTableRow();
            foreach (var cellEl in rowEl.Elements(Table + "table-cell"))
            {
                var cellStyle = ResolveMergedStyle((string?)cellEl.Attribute(Table + "style-name"), styles);
                var cell = new FlowTableCell
                {
                    ShadingHex = cellStyle.CellBgHex,
                    ColumnSpan = int.TryParse((string?)cellEl.Attribute(Table + "number-columns-spanned"), out int cs) ? Math.Max(1, cs) : 1,
                    RowSpan = int.TryParse((string?)cellEl.Attribute(Table + "number-rows-spanned"), out int rs) ? Math.Max(1, rs) : 1,
                    Paragraphs = []
                };
                var blocks = new List<FlowBlock>();
                ParseElements(cellEl.Elements(), blocks, archive, styles, new(), -1, FlowListKind.None, ct);
                cell.Paragraphs.AddRange(blocks.OfType<FlowParagraphBlock>());
                if (cell.Paragraphs.Count == 0) cell.Paragraphs.Add(new FlowParagraphBlock());
                row.Cells.Add(cell);
            }
            if (row.Cells.Count > 0) table.Rows.Add(row);
        }
        return table;
    }

    private static FlowRun BuildRun(string text, OdtStyleInfo s, string? href) => new()
    {
        Text = text,
        FontFamily = s.FontFamily,
        FontSizePt = s.FontSizePt,
        IsBold = s.IsBold == true,
        IsItalic = s.IsItalic == true,
        UnderlineStyle = s.Underline ?? FlowUnderlineStyle.None,
        IsStrikethrough = s.IsStrikethrough == true,
        IsSuperscript = s.IsSuperscript == true,
        IsSubscript = s.IsSubscript == true,
        ForegroundHex = s.ForegroundHex,
        HighlightHex = s.BackgroundHex,
        HyperlinkUri = href
    };

    private static OdtStyleInfo MergeOverlay(OdtStyleInfo baseS, OdtStyleInfo over) => new()
    {
        FontFamily = over.FontFamily ?? baseS.FontFamily,
        FontSizePt = over.FontSizePt ?? baseS.FontSizePt,
        IsBold = over.IsBold ?? baseS.IsBold,
        IsItalic = over.IsItalic ?? baseS.IsItalic,
        Underline = over.Underline ?? baseS.Underline,
        IsStrikethrough = over.IsStrikethrough ?? baseS.IsStrikethrough,
        IsSuperscript = over.IsSuperscript ?? baseS.IsSuperscript,
        IsSubscript = over.IsSubscript ?? baseS.IsSubscript,
        ForegroundHex = over.ForegroundHex ?? baseS.ForegroundHex,
        BackgroundHex = over.BackgroundHex ?? baseS.BackgroundHex
    };

    private static string MapHeadingLevel(string? level) => level switch
    {
        "1" => FlowStyleIds.Heading1,
        "2" => FlowStyleIds.Heading2,
        "3" => FlowStyleIds.Heading3,
        "4" => FlowStyleIds.Heading4,
        "5" => FlowStyleIds.Heading5,
        "6" => FlowStyleIds.Heading6,
        _ => FlowStyleIds.Heading1
    };

    private static string MapNamedStyle(string? styleName, Dictionary<string, OdtStyleInfo> styles)
    {
        if (string.IsNullOrWhiteSpace(styleName)) return FlowStyleIds.Normal;
        string cur = styleName;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (!string.IsNullOrWhiteSpace(cur) && seen.Add(cur))
        {
            string norm = FlowStyleIds.Normalize(cur.Replace('_', ' '));
            if (norm != FlowStyleIds.Normal) return norm;
            if (styles.TryGetValue(cur, out var s) && !string.IsNullOrWhiteSpace(s.ParentStyle))
                cur = s.ParentStyle;
            else break;
        }
        return FlowStyleIds.Normal;
    }
}
