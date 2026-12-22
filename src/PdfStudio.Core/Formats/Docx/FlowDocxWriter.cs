using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.Core.Formats.Docx;

/// <summary>
/// Atomic, in-place diffing OpenXML (.docx) writer preserving untouched elements,
/// comments, tracked changes, drawings, numbering schema order, and section properties.
/// </summary>
public static partial class FlowDocxWriter
{
    public static Task SaveAtomicAsync(string targetFilePath, FlowDocument flow, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            string dir = Path.GetDirectoryName(targetFilePath) ?? ".";
            Directory.CreateDirectory(dir);
            string tempPath = Path.Combine(dir, $".{Path.GetFileName(targetFilePath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                if (flow.OriginalPackageBytes is { Length: > 0 } origBytes)
                {
                    File.WriteAllBytes(tempPath, origBytes);
                    using var doc = WordprocessingDocument.Open(tempPath, isEditable: true);
                    var mainPart = doc.MainDocumentPart ?? doc.AddMainDocumentPart();
                    mainPart.Document ??= new Document(new Body());
                    var body = mainPart.Document.Body ?? mainPart.Document.AppendChild(new Body());
                    EnsureStylesAndNumbering(mainPart);
                    DiffAndUpdateBody(mainPart, body, flow.Blocks, ct);
                    if (flow.ArePageSettingsModified) ApplyPageSettings(mainPart, body, flow.PageSettings);
                    mainPart.Document.Save();
                }
                else
                {
                    using var doc = WordprocessingDocument.Create(tempPath, WordprocessingDocumentType.Document);
                    var mainPart = doc.AddMainDocumentPart();
                    mainPart.Document = new Document(new Body());
                    var body = mainPart.Document.Body!;
                    EnsureStylesAndNumbering(mainPart);
                    foreach (var block in flow.Blocks)
                    {
                        ct.ThrowIfCancellationRequested();
                        body.AppendChild(BuildElement(mainPart, block));
                    }
                    ApplyPageSettings(mainPart, body, flow.PageSettings);
                    mainPart.Document.Save();
                }

                var info = new FileInfo(tempPath);
                if (!info.Exists || info.Length == 0)
                    throw new IOException("Atomic DOCX save verification failed.");

                flow.OriginalPackageBytes = File.ReadAllBytes(tempPath);
                flow.BaselinePageSettings = flow.PageSettings.Clone();
                foreach (var b in flow.Blocks) b.BaselineSnapshot = b.Clone(false);
                File.Move(tempPath, targetFilePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* ignore */ }
                }
            }
        }, ct);
    }

    private static void DiffAndUpdateBody(MainDocumentPart mainPart, Body body, IReadOnlyList<FlowBlock> blocks, CancellationToken ct)
    {
        var origChildren = body.ChildElements.ToList();
        var retained = new HashSet<int>();
        foreach (var b in blocks)
        {
            if (b.SourceBodyElementIndex is int idx && idx >= 0 && idx < origChildren.Count)
                retained.Add(idx);
        }

        for (int i = 0; i < origChildren.Count; i++)
        {
            if (!retained.Contains(i) && origChildren[i] is Paragraph or Table)
                origChildren[i].Remove();
        }

        var sectPr = body.Elements<SectionProperties>().LastOrDefault();
        OpenXmlElement? lastPlaced = null;

        foreach (var block in blocks)
        {
            ct.ThrowIfCancellationRequested();
            OpenXmlElement? placed = null;
            if (block.SourceBodyElementIndex is int srcIdx && srcIdx >= 0 && srcIdx < origChildren.Count)
            {
                var origEl = origChildren[srcIdx];
                bool unmodified = block.BaselineSnapshot is not null && block.ContentEquals(block.BaselineSnapshot);
                if (unmodified && ((origEl is Paragraph && block is not FlowTableBlock) || (origEl is Table && block is FlowTableBlock)))
                {
                    placed = origEl;
                }
                else if (origEl is Paragraph ep && block is FlowParagraphBlock fp)
                {
                    UpdateParagraphInPlace(mainPart, ep, fp);
                    placed = ep;
                }
                else if (origEl is Table et && block is FlowTableBlock ft)
                {
                    UpdateTableInPlace(mainPart, et, ft);
                    placed = et;
                }
                else
                {
                    placed = BuildElement(mainPart, block);
                    origEl.InsertAfterSelf(placed);
                    origEl.Remove();
                }

                if (lastPlaced is not null && placed.PreviousSibling() != lastPlaced && placed.Parent == body && !IsAfter(lastPlaced, placed))
                {
                    placed.Remove();
                    lastPlaced.InsertAfterSelf(placed);
                }
            }
            else
            {
                placed = BuildElement(mainPart, block);
                if (lastPlaced is not null && lastPlaced.Parent == body) lastPlaced.InsertAfterSelf(placed);
                else if (sectPr is not null && sectPr.Parent == body) body.InsertBefore(placed, sectPr);
                else body.AppendChild(placed);
            }

            if (placed is not null) lastPlaced = placed;
        }

        var finalChildren = body.ChildElements.ToList();
        int nextIdx = 0;
        foreach (var b in blocks)
        {
            while (nextIdx < finalChildren.Count && finalChildren[nextIdx] is not Paragraph and not Table) nextIdx++;
            if (nextIdx < finalChildren.Count) b.SourceBodyElementIndex = nextIdx++;
        }
    }

    private static bool IsAfter(OpenXmlElement a, OpenXmlElement b)
    {
        for (var cur = a.NextSibling(); cur is not null; cur = cur.NextSibling())
            if (ReferenceEquals(cur, b)) return true;
        return false;
    }

    private static OpenXmlElement BuildElement(MainDocumentPart mainPart, FlowBlock block) => block switch
    {
        FlowTableBlock t => BuildTable(mainPart, t),
        FlowImageBlock img => BuildImageParagraph(mainPart, img),
        FlowPageBreakBlock => new Paragraph(new Run(new Break { Type = BreakValues.Page })),
        FlowHorizontalRuleBlock hr => new Paragraph(new ParagraphProperties(
            new ParagraphBorders(new BottomBorder
            {
                Val = BorderValues.Single,
                Size = (uint)Math.Max(4, Math.Round(hr.ThicknessPt * 8)),
                Color = FlowDocxHelpers.StripHash(hr.ColorHex)
            }))),
        FlowParagraphBlock p => BuildParagraph(mainPart, p),
        _ => new Paragraph()
    };

    private static void EnsureStylesAndNumbering(MainDocumentPart mainPart)
    {
        var stylesPart = mainPart.StyleDefinitionsPart ?? mainPart.AddNewPart<StyleDefinitionsPart>();
        stylesPart.Styles ??= new Styles();
        EnsureStyle(stylesPart.Styles, FlowStyleIds.Heading1, "Heading 1", "32", true, "185ABD");
        EnsureStyle(stylesPart.Styles, FlowStyleIds.Heading2, "Heading 2", "26", true, "185ABD");
        EnsureStyle(stylesPart.Styles, FlowStyleIds.Heading3, "Heading 3", "24", true, "1F4E79");
        EnsureStyle(stylesPart.Styles, FlowStyleIds.Heading4, "Heading 4", "22", true, "1F4E79");
        EnsureStyle(stylesPart.Styles, FlowStyleIds.Title, "Title", "48", true, "1F1F1F");
        EnsureStyle(stylesPart.Styles, FlowStyleIds.Subtitle, "Subtitle", "26", false, "5C5C5C");
        EnsureStyle(stylesPart.Styles, FlowStyleIds.Quote, "Quote", "22", false, "4A5568");
        EnsureStyle(stylesPart.Styles, FlowStyleIds.Code, "Code", "20", false, "1F1F1F");
        stylesPart.Styles.Save();

        var numPart = mainPart.NumberingDefinitionsPart ?? mainPart.AddNewPart<NumberingDefinitionsPart>();
        numPart.Numbering ??= new Numbering();
        EnsureAbstractNum(numPart.Numbering, 101, NumberFormatValues.Bullet, ["•", "◦", "▪", "•", "◦", "▪"]);
        EnsureAbstractNum(numPart.Numbering, 102, NumberFormatValues.Decimal, ["%1.", "%2.", "%3.", "%4.", "%5.", "%6."]);
        numPart.Numbering.Save();
    }

    private static void EnsureStyle(Styles styles, string id, string name, string halfPt, bool bold, string color)
    {
        if (styles.Elements<Style>().Any(s => string.Equals(s.StyleId?.Value, id, StringComparison.OrdinalIgnoreCase))) return;
        var rPr = new StyleRunProperties(new FontSize { Val = halfPt }, new Color { Val = color });
        if (bold) rPr.AppendChild(new Bold());
        styles.AppendChild(new Style(new StyleName { Val = name }, new BasedOn { Val = "Normal" }, rPr)
        {
            Type = StyleValues.Paragraph,
            StyleId = id
        });
    }

    private static void EnsureAbstractNum(Numbering numbering, int id, NumberFormatValues fmt, string[] markers)
    {
        if (!numbering.Elements<AbstractNum>().Any(a => a.AbstractNumberId?.Value == id))
        {
            var abs = new AbstractNum { AbstractNumberId = id };
            for (int lvl = 0; lvl < markers.Length; lvl++)
            {
                abs.AppendChild(new Level(
                    new NumberingFormat { Val = fmt },
                    new LevelText { Val = markers[lvl] },
                    new ParagraphProperties(new Indentation { Left = ((lvl + 1) * 360).ToString(CultureInfo.InvariantCulture), Hanging = "180" }))
                { LevelIndex = lvl });
            }
            var firstInst = numbering.Elements<NumberingInstance>().FirstOrDefault();
            if (firstInst is not null) numbering.InsertBefore(abs, firstInst);
            else numbering.AppendChild(abs);
        }

        if (!numbering.Elements<NumberingInstance>().Any(n => n.NumberID?.Value == id))
            numbering.AppendChild(new NumberingInstance(new AbstractNumId { Val = id }) { NumberID = id });
    }

    private static void ApplyPageSettings(MainDocumentPart mainPart, Body body, FlowPageSettings ps)
    {
        var sectPr = body.Elements<SectionProperties>().LastOrDefault() ?? body.AppendChild(new SectionProperties());
        sectPr.RemoveAllChildren<PageSize>();
        sectPr.RemoveAllChildren<PageMargin>();
        sectPr.AppendChild(new PageSize
        {
            Width = (uint)Math.Round(ps.PageWidthPt * 20),
            Height = (uint)Math.Round(ps.PageHeightPt * 20),
            Orient = ps.Orientation == PageOrientation.Landscape ? PageOrientationValues.Landscape : PageOrientationValues.Portrait
        });
        sectPr.AppendChild(new PageMargin
        {
            Top = (int)Math.Round(ps.MarginTopPt * 20),
            Bottom = (int)Math.Round(ps.MarginBottomPt * 20),
            Left = (uint)Math.Round(ps.MarginLeftPt * 20),
            Right = (uint)Math.Round(ps.MarginRightPt * 20),
            Header = (uint)Math.Round(ps.HeaderMarginPt * 20),
            Footer = (uint)Math.Round(ps.FooterMarginPt * 20)
        });

        UpdateHeaderFooter(mainPart, sectPr, ps.HeaderText, isHeader: true);
        UpdateHeaderFooter(mainPart, sectPr, ps.FooterText, isHeader: false);
    }

    private static void UpdateHeaderFooter(MainDocumentPart mainPart, SectionProperties sectPr, string text, bool isHeader)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (isHeader)
        {
            var existingRef = sectPr.Elements<HeaderReference>().FirstOrDefault(r => r.Type?.Value == HeaderFooterValues.Default);
            HeaderPart hp = existingRef?.Id?.Value is { Length: > 0 } id && mainPart.TryGetPartById(id, out var p) && p is HeaderPart h
                ? h : mainPart.AddNewPart<HeaderPart>();
            hp.Header = new Header(new Paragraph(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve })));
            hp.Header.Save();
            if (existingRef is null)
                sectPr.PrependChild(new HeaderReference { Type = HeaderFooterValues.Default, Id = mainPart.GetIdOfPart(hp) });
        }
        else
        {
            var existingRef = sectPr.Elements<FooterReference>().FirstOrDefault(r => r.Type?.Value == HeaderFooterValues.Default);
            FooterPart fp = existingRef?.Id?.Value is { Length: > 0 } id && mainPart.TryGetPartById(id, out var p) && p is FooterPart f
                ? f : mainPart.AddNewPart<FooterPart>();
            fp.Footer = new Footer(new Paragraph(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve })));
            fp.Footer.Save();
            if (existingRef is null)
                sectPr.PrependChild(new FooterReference { Type = HeaderFooterValues.Default, Id = mainPart.GetIdOfPart(fp) });
        }
    }
}
