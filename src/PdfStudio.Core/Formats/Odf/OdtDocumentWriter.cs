using System.Xml.Linq;
using PdfStudio.Core.Documents.Flow;
using static PdfStudio.Core.Formats.Odf.OdtXmlHelpers;

namespace PdfStudio.Core.Formats.Odf;

internal static class OdtDocumentWriter
{
    public static Task SaveAtomicAsync(string targetFilePath, FlowDocument document, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            WriteOdfArchiveAtomic(targetFilePath, OdtDocumentService.OdtMimeType, (archive, manifest) =>
            {
                var autoStyles = new List<XElement>();
                var bodyElements = new List<XElement>();
                var styleIndex = new Dictionary<string, string>(StringComparer.Ordinal);
                int imgCounter = 0;

                var listBulletStyle = BuildListStyle("LBullet", numbered: false);
                var listNumberStyle = BuildListStyle("LNumber", numbered: true);
                autoStyles.Add(listBulletStyle);
                autoStyles.Add(listNumberStyle);

                bool pendingPageBreak = false;
                int i = 0;
                while (i < document.Blocks.Count)
                {
                    ct.ThrowIfCancellationRequested();
                    var block = document.Blocks[i];
                    if (block is FlowPageBreakBlock)
                    {
                        pendingPageBreak = true;
                        i++;
                        continue;
                    }

                    if (block is FlowParagraphBlock p && p.ListKind != FlowListKind.None)
                    {
                        var kind = p.ListKind;
                        var listEl = new XElement(Text + "list",
                            new XAttribute(Text + "style-name", kind == FlowListKind.Numbered ? "LNumber" : "LBullet"));
                        while (i < document.Blocks.Count && document.Blocks[i] is FlowParagraphBlock lp && lp.ListKind == kind)
                        {
                            var li = new XElement(Text + "list-item",
                                BuildParagraphOrHeading(lp, autoStyles, styleIndex, pendingPageBreak));
                            pendingPageBreak = false;
                            listEl.Add(li);
                            i++;
                        }
                        bodyElements.Add(listEl);
                        continue;
                    }

                    if (block is FlowParagraphBlock para)
                    {
                        bodyElements.Add(BuildParagraphOrHeading(para, autoStyles, styleIndex, pendingPageBreak));
                        pendingPageBreak = false;
                    }
                    else if (block is FlowTableBlock table)
                    {
                        bodyElements.Add(BuildTable(table, autoStyles, styleIndex));
                        pendingPageBreak = false;
                    }
                    else if (block is FlowImageBlock img && img.ImageBytes.Length > 0)
                    {
                        string ext = MimeTypeToExtension(img.MimeType);
                        string relPath = $"Pictures/img{++imgCounter}{ext}";
                        WriteBinaryEntry(archive, relPath, img.ImageBytes);
                        manifest.Add((relPath, img.MimeType));
                        bodyElements.Add(new XElement(Text + "p",
                            new XElement(Draw + "frame",
                                new XAttribute(SvgNs + "width", FormatPt(img.WidthPt)),
                                new XAttribute(SvgNs + "height", FormatPt(img.HeightPt)),
                                new XElement(Draw + "image",
                                    new XAttribute(Xlink + "href", relPath),
                                    new XAttribute(Xlink + "type", "simple"),
                                    new XAttribute(Xlink + "show", "embed"),
                                    new XAttribute(Xlink + "actuate", "onLoad")),
                                string.IsNullOrWhiteSpace(img.AltText) ? null : new XElement(SvgNs + "title", img.AltText))));
                        pendingPageBreak = false;
                    }
                    else if (block is FlowHorizontalRuleBlock)
                    {
                        string hrStyle = RegisterParagraphStyle(autoStyles, styleIndex,
                            new FlowParagraphBlock { SpaceBeforePt = 6, SpaceAfterPt = 6 }, pendingPageBreak, addBottomBorder: true);
                        bodyElements.Add(new XElement(Text + "p", new XAttribute(Text + "style-name", hrStyle)));
                        pendingPageBreak = false;
                    }

                    i++;
                }

                var stylesDoc = BuildStylesXml(document);
                var contentDoc = new XDocument(
                    new XDeclaration("1.0", "UTF-8", null),
                    new XElement(Office + "document-content",
                        new XAttribute(XNamespace.Xmlns + "office", Office),
                        new XAttribute(XNamespace.Xmlns + "text", Text),
                        new XAttribute(XNamespace.Xmlns + "table", Table),
                        new XAttribute(XNamespace.Xmlns + "style", Style),
                        new XAttribute(XNamespace.Xmlns + "fo", Fo),
                        new XAttribute(XNamespace.Xmlns + "draw", Draw),
                        new XAttribute(XNamespace.Xmlns + "xlink", Xlink),
                        new XAttribute(XNamespace.Xmlns + "svg", SvgNs),
                        new XAttribute(Office + "version", "1.2"),
                        new XElement(Office + "automatic-styles", autoStyles),
                        new XElement(Office + "body",
                            new XElement(Office + "text", bodyElements))));

                WriteXmlEntry(archive, "meta.xml", BuildMetaXml(Path.GetFileNameWithoutExtension(targetFilePath)));
                WriteXmlEntry(archive, "styles.xml", stylesDoc);
                WriteXmlEntry(archive, "content.xml", contentDoc);
                manifest.Add(("meta.xml", "text/xml"));
                manifest.Add(("styles.xml", "text/xml"));
                manifest.Add(("content.xml", "text/xml"));
            });
        }, ct);
    }

    private static XDocument BuildStylesXml(FlowDocument document)
    {
        var ps = document.PageSettings;
        var namedStyles = new List<XElement>();
        foreach (var st in document.StyleSheet.Styles.Values)
        {
            namedStyles.Add(new XElement(Style + "style",
                new XAttribute(Style + "name", st.StyleId),
                new XAttribute(Style + "display-name", st.DisplayName),
                new XAttribute(Style + "family", "paragraph"),
                new XElement(Style + "paragraph-properties",
                    new XAttribute(Fo + "margin-top", FormatPt(st.SpaceBeforePt)),
                    new XAttribute(Fo + "margin-bottom", FormatPt(st.SpaceAfterPt)),
                    new XAttribute(Fo + "line-height", $"{Math.Round(st.LineSpacing * 100)}%")),
                new XElement(Style + "text-properties",
                    new XAttribute(Fo + "font-family", st.FontFamily),
                    new XAttribute(Fo + "font-size", FormatPt(st.FontSizePt)),
                    st.IsBold ? new XAttribute(Fo + "font-weight", "bold") : null,
                    st.IsItalic ? new XAttribute(Fo + "font-style", "italic") : null,
                    new XAttribute(Fo + "color", st.ForegroundHex))));
        }

        var master = new XElement(Style + "master-page",
            new XAttribute(Style + "name", "Standard"),
            new XAttribute(Style + "page-layout-name", "Mpm1"));
        if (!string.IsNullOrWhiteSpace(ps.HeaderText))
            master.Add(new XElement(Style + "header", new XElement(Text + "p", ps.HeaderText)));
        if (!string.IsNullOrWhiteSpace(ps.FooterText) || ps.ShowPageNumbers)
        {
            var fp = new XElement(Text + "p");
            if (!string.IsNullOrWhiteSpace(ps.FooterText)) fp.Add(ps.FooterText + " ");
            if (ps.ShowPageNumbers) fp.Add(new XElement(Text + "page-number", "1"));
            master.Add(new XElement(Style + "footer", fp));
        }

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(Office + "document-styles",
                new XAttribute(XNamespace.Xmlns + "office", Office),
                new XAttribute(XNamespace.Xmlns + "style", Style),
                new XAttribute(XNamespace.Xmlns + "fo", Fo),
                new XAttribute(XNamespace.Xmlns + "text", Text),
                new XAttribute(Office + "version", "1.2"),
                new XElement(Office + "styles", namedStyles),
                new XElement(Office + "automatic-styles",
                    new XElement(Style + "page-layout",
                        new XAttribute(Style + "name", "Mpm1"),
                        new XElement(Style + "page-layout-properties",
                            new XAttribute(Fo + "page-width", FormatPt(ps.PageWidthPt)),
                            new XAttribute(Fo + "page-height", FormatPt(ps.PageHeightPt)),
                            new XAttribute(Style + "print-orientation", ps.Orientation == PageOrientation.Landscape ? "landscape" : "portrait"),
                            new XAttribute(Fo + "margin-top", FormatPt(ps.MarginTopPt)),
                            new XAttribute(Fo + "margin-bottom", FormatPt(ps.MarginBottomPt)),
                            new XAttribute(Fo + "margin-left", FormatPt(ps.MarginLeftPt)),
                            new XAttribute(Fo + "margin-right", FormatPt(ps.MarginRightPt))))),
                new XElement(Office + "master-styles", master)));
    }

    private static XElement BuildParagraphOrHeading(
        FlowParagraphBlock p,
        List<XElement> autoStyles,
        Dictionary<string, string> styleIndex,
        bool breakBefore)
    {
        string styleName = RegisterParagraphStyle(autoStyles, styleIndex, p, breakBefore, addBottomBorder: false);
        int? hLevel = FlowStyleIds.Normalize(p.StyleId) switch
        {
            FlowStyleIds.Heading1 => 1,
            FlowStyleIds.Heading2 => 2,
            FlowStyleIds.Heading3 => 3,
            FlowStyleIds.Heading4 => 4,
            FlowStyleIds.Heading5 => 5,
            FlowStyleIds.Heading6 => 6,
            _ => null
        };

        var el = hLevel.HasValue
            ? new XElement(Text + "h",
                new XAttribute(Text + "style-name", styleName),
                new XAttribute(Text + "outline-level", hLevel.Value))
            : new XElement(Text + "p", new XAttribute(Text + "style-name", styleName));

        foreach (var run in p.Runs)
        {
            if (string.IsNullOrEmpty(run.Text)) continue;
            string rStyle = RegisterTextStyle(autoStyles, styleIndex, run);
            XNode content = BuildRunContent(run.Text, rStyle);
            if (!string.IsNullOrWhiteSpace(run.HyperlinkUri))
            {
                el.Add(new XElement(Text + "a",
                    new XAttribute(Xlink + "href", run.HyperlinkUri),
                    new XAttribute(Xlink + "type", "simple"),
                    content));
            }
            else
            {
                el.Add(content);
            }
        }
        return el;
    }

    private static XNode BuildRunContent(string text, string styleName)
    {
        var span = new XElement(Text + "span", new XAttribute(Text + "style-name", styleName));
        string[] lines = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0) span.Add(new XElement(Text + "line-break"));
            if (lines[i].Length > 0) span.Add(lines[i]);
        }
        return span;
    }

    private static XElement BuildTable(FlowTableBlock tbl, List<XElement> autoStyles, Dictionary<string, string> styleIndex)
    {
        var tEl = new XElement(Table + "table");
        int cols = Math.Max(1, tbl.ColumnCount);
        for (int c = 0; c < cols; c++)
        {
            double w = c < tbl.ColumnWidthsPt.Count ? tbl.ColumnWidthsPt[c] : 120;
            string colKey = $"col:{Math.Round(w, 1)}";
            if (!styleIndex.TryGetValue(colKey, out string? colName))
            {
                colName = $"Co{styleIndex.Count + 1}";
                styleIndex[colKey] = colName;
                autoStyles.Add(new XElement(Style + "style",
                    new XAttribute(Style + "name", colName),
                    new XAttribute(Style + "family", "table-column"),
                    new XElement(Style + "table-column-properties",
                        new XAttribute(Style + "column-width", FormatPt(w)))));
            }
            tEl.Add(new XElement(Table + "table-column", new XAttribute(Table + "style-name", colName)));
        }

        foreach (var row in tbl.Rows)
        {
            var rEl = new XElement(Table + "table-row");
            foreach (var cell in row.Cells)
            {
                string cellKey = $"cell:{cell.ShadingHex ?? ""}";
                if (!styleIndex.TryGetValue(cellKey, out string? cellStyle))
                {
                    cellStyle = $"Ce{styleIndex.Count + 1}";
                    styleIndex[cellKey] = cellStyle;
                    autoStyles.Add(new XElement(Style + "style",
                        new XAttribute(Style + "name", cellStyle),
                        new XAttribute(Style + "family", "table-cell"),
                        new XElement(Style + "table-cell-properties",
                            new XAttribute(Fo + "border", "0.5pt solid #C6C6C6"),
                            new XAttribute(Fo + "padding", "4pt"),
                            string.IsNullOrWhiteSpace(cell.ShadingHex) ? null : new XAttribute(Fo + "background-color", cell.ShadingHex))));
                }
                var cEl = new XElement(Table + "table-cell", new XAttribute(Table + "style-name", cellStyle));
                foreach (var cp in cell.Paragraphs)
                    cEl.Add(BuildParagraphOrHeading(cp, autoStyles, styleIndex, breakBefore: false));
                rEl.Add(cEl);
            }
            tEl.Add(rEl);
        }
        return tEl;
    }

    private static string RegisterParagraphStyle(
        List<XElement> autoStyles,
        Dictionary<string, string> index,
        FlowParagraphBlock p,
        bool breakBefore,
        bool addBottomBorder)
    {
        string key = $"p:{p.StyleId}|{p.Alignment}|{p.SpaceBeforePt:0.#}|{p.SpaceAfterPt:0.#}|{p.LeftIndentPt:0.#}|{p.RightIndentPt:0.#}|{p.FirstLineIndentPt:0.#}|{p.LineSpacing:0.##}|{breakBefore}|{addBottomBorder}";
        if (index.TryGetValue(key, out string? existing)) return existing;
        string name = $"P{index.Count + 1}";
        index[key] = name;

        string align = p.Alignment switch
        {
            FlowTextAlignment.Center => "center",
            FlowTextAlignment.Right => "end",
            FlowTextAlignment.Justify => "justify",
            _ => "start"
        };
        autoStyles.Add(new XElement(Style + "style",
            new XAttribute(Style + "name", name),
            new XAttribute(Style + "family", "paragraph"),
            new XAttribute(Style + "parent-style-name", FlowStyleIds.Normalize(p.StyleId)),
            new XElement(Style + "paragraph-properties",
                new XAttribute(Fo + "text-align", align),
                new XAttribute(Fo + "margin-top", FormatPt(p.SpaceBeforePt)),
                new XAttribute(Fo + "margin-bottom", FormatPt(p.SpaceAfterPt)),
                new XAttribute(Fo + "margin-left", FormatPt(p.LeftIndentPt)),
                new XAttribute(Fo + "margin-right", FormatPt(p.RightIndentPt)),
                new XAttribute(Fo + "text-indent", FormatPt(p.FirstLineIndentPt)),
                new XAttribute(Fo + "line-height", $"{Math.Round(p.LineSpacing * 100)}%"),
                breakBefore ? new XAttribute(Fo + "break-before", "page") : null,
                addBottomBorder ? new XAttribute(Fo + "border-bottom", "1pt solid #C6C6C6") : null)));
        return name;
    }

    private static string RegisterTextStyle(List<XElement> autoStyles, Dictionary<string, string> index, FlowRun r)
    {
        string key = $"t:{r.FontFamily}|{r.FontSizePt}|{r.IsBold}|{r.IsItalic}|{r.UnderlineStyle}|{r.IsStrikethrough}|{r.IsSuperscript}|{r.IsSubscript}|{r.ForegroundHex}|{r.HighlightHex}";
        if (index.TryGetValue(key, out string? existing)) return existing;
        string name = $"T{index.Count + 1}";
        index[key] = name;

        var tp = new XElement(Style + "text-properties");
        if (!string.IsNullOrWhiteSpace(r.FontFamily)) tp.Add(new XAttribute(Fo + "font-family", r.FontFamily));
        if (r.FontSizePt is > 0) tp.Add(new XAttribute(Fo + "font-size", FormatPt(r.FontSizePt.Value)));
        if (r.IsBold) tp.Add(new XAttribute(Fo + "font-weight", "bold"));
        if (r.IsItalic) tp.Add(new XAttribute(Fo + "font-style", "italic"));
        if (r.UnderlineStyle != FlowUnderlineStyle.None)
        {
            tp.Add(new XAttribute(Style + "text-underline-style", r.UnderlineStyle switch
            {
                FlowUnderlineStyle.Dotted => "dotted",
                FlowUnderlineStyle.Dashed => "dash",
                _ => "solid"
            }));
            if (r.UnderlineStyle == FlowUnderlineStyle.Double)
                tp.Add(new XAttribute(Style + "text-underline-type", "double"));
        }
        if (r.IsStrikethrough) tp.Add(new XAttribute(Style + "text-line-through-style", "solid"));
        if (r.IsSuperscript) tp.Add(new XAttribute(Style + "text-position", "super 58%"));
        else if (r.IsSubscript) tp.Add(new XAttribute(Style + "text-position", "sub 58%"));
        if (!string.IsNullOrWhiteSpace(r.ForegroundHex)) tp.Add(new XAttribute(Fo + "color", r.ForegroundHex));
        if (!string.IsNullOrWhiteSpace(r.HighlightHex)) tp.Add(new XAttribute(Fo + "background-color", r.HighlightHex));

        autoStyles.Add(new XElement(Style + "style",
            new XAttribute(Style + "name", name),
            new XAttribute(Style + "family", "text"),
            tp));
        return name;
    }

    private static XElement BuildListStyle(string name, bool numbered)
    {
        var el = new XElement(Text + "list-style", new XAttribute(Style + "name", name));
        for (int lvl = 1; lvl <= 6; lvl++)
        {
            el.Add(numbered
                ? new XElement(Text + "list-level-style-number",
                    new XAttribute(Text + "level", lvl),
                    new XAttribute(Style + "num-format", "1"),
                    new XAttribute(Style + "num-suffix", "."))
                : new XElement(Text + "list-level-style-bullet",
                    new XAttribute(Text + "level", lvl),
                    new XAttribute(Text + "bullet-char", lvl % 2 == 1 ? "•" : "◦")));
        }
        return el;
    }
}
