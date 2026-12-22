using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PdfStudio.Core.Documents.Flow;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace PdfStudio.Core.Formats.Docx;

/// <summary>
/// Full-fidelity OpenXML (.docx) reader producing a <see cref="FlowDocument"/> with baseline snapshots.
/// </summary>
public static class FlowDocxReader
{
    public static Task<FlowDocument> LoadAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            byte[] bytes = File.ReadAllBytes(filePath);
            using var ms = new MemoryStream(bytes, writable: false);
            using var doc = WordprocessingDocument.Open(ms, isEditable: false);
            return ReadFromPackage(doc, bytes, ct);
        }, ct);
    }

    private static FlowDocument ReadFromPackage(WordprocessingDocument doc, byte[] bytes, CancellationToken ct)
    {
        var flow = new FlowDocument { OriginalPackageBytes = bytes };
        var mainPart = doc.MainDocumentPart;
        var body = mainPart?.Document?.Body;
        if (body is null)
        {
            flow.Blocks.Add(new FlowParagraphBlock());
            flow.BaselinePageSettings = flow.PageSettings.Clone();
            return flow;
        }

        ReadStyles(mainPart?.StyleDefinitionsPart, flow.StyleSheet);
        var sectPr = body.Elements<SectionProperties>().LastOrDefault();
        if (sectPr is not null) ReadPageSettings(mainPart!, sectPr, flow.PageSettings);
        flow.BaselinePageSettings = flow.PageSettings.Clone();

        var numberingFormats = ReadNumberingFormats(mainPart?.NumberingDefinitionsPart);
        var hyperlinkMap = BuildHyperlinkMap(mainPart);
        var detectedUnsupported = new HashSet<string>(StringComparer.Ordinal);

        int bodyIdx = 0;
        foreach (var child in body.ChildElements)
        {
            ct.ThrowIfCancellationRequested();
            if (child is Paragraph p)
            {
                if (TryParseStandalonePageBreak(p, bodyIdx, out var pageBreak))
                {
                    pageBreak.BaselineSnapshot = pageBreak.Clone(false);
                    flow.Blocks.Add(pageBreak);
                }
                else if (TryParseStandaloneHorizontalRule(p, bodyIdx, out var hr))
                {
                    hr.BaselineSnapshot = hr.Clone(false);
                    flow.Blocks.Add(hr);
                }
                else if (TryParseStandaloneImage(mainPart!, p, bodyIdx, out var imgBlock))
                {
                    imgBlock.BaselineSnapshot = imgBlock.Clone(false);
                    flow.Blocks.Add(imgBlock);
                }
                else
                {
                    var block = ParseParagraph(p, bodyIdx, numberingFormats, hyperlinkMap, detectedUnsupported);
                    block.BaselineSnapshot = block.Clone(false);
                    flow.Blocks.Add(block);
                }
            }
            else if (child is Table tbl)
            {
                var block = ParseTable(tbl, bodyIdx, numberingFormats, hyperlinkMap, detectedUnsupported);
                block.BaselineSnapshot = block.Clone(false);
                flow.Blocks.Add(block);
            }
            else if (child is not SectionProperties and not BookmarkStart and not BookmarkEnd)
            {
                detectedUnsupported.Add(child.LocalName);
            }
            bodyIdx++;
        }

        if (detectedUnsupported.Count > 0)
        {
            flow.HasUnsupportedElements = true;
            flow.UnsupportedElementsWarning =
                $"Document contains complex Word elements ({string.Join(", ", detectedUnsupported.OrderBy(s => s))}). " +
                "Unmodified sections are preserved in place; edited blocks keep surrounding elements intact.";
        }

        if (flow.Blocks.Count == 0) flow.Blocks.Add(new FlowParagraphBlock());
        return flow;
    }

    private static void ReadStyles(StyleDefinitionsPart? part, FlowStyleSheet sheet)
    {
        if (part?.Styles is null) return;
        foreach (var s in part.Styles.Elements<Style>())
        {
            if (s.Type?.Value != StyleValues.Paragraph || string.IsNullOrWhiteSpace(s.StyleId?.Value)) continue;
            string normId = FlowStyleIds.Normalize(s.StyleId.Value);
            if (!sheet.Styles.TryGetValue(normId, out var target)) continue;
            var rPr = s.StyleRunProperties;
            if (rPr?.RunFonts?.Ascii?.Value is { Length: > 0 } font) target.FontFamily = font;
            if (rPr?.FontSize?.Val?.Value is { } sz && double.TryParse(sz, NumberStyles.Float, CultureInfo.InvariantCulture, out double hp))
                target.FontSizePt = Math.Clamp(hp * 0.5, 6, 96);
            if (rPr?.Color?.Val?.Value is { } col && FlowDocxHelpers.NormalizeColorHex(col) is { } hex)
                target.ForegroundHex = hex;
        }
    }

    private static void ReadPageSettings(MainDocumentPart mainPart, SectionProperties sectPr, FlowPageSettings settings)
    {
        settings.OriginalSectionPropertiesXml = sectPr.OuterXml;
        var pgSz = sectPr.GetFirstChild<PageSize>();
        if (pgSz?.Width?.Value is uint wTw && pgSz.Height?.Value is uint hTw)
        {
            double wPt = wTw / 20.0;
            double hPt = hTw / 20.0;
            settings.Orientation = pgSz.Orient?.Value == PageOrientationValues.Landscape || wPt > hPt
                ? PageOrientation.Landscape
                : PageOrientation.Portrait;
            double portraitW = Math.Min(wPt, hPt);
            double portraitH = Math.Max(wPt, hPt);
            if (Math.Abs(portraitW - 595.28) < 4 && Math.Abs(portraitH - 841.89) < 4)
                settings.PaperSize = PaperSizePreset.A4;
            else if (Math.Abs(portraitW - 612) < 4 && Math.Abs(portraitH - 1008) < 4)
                settings.PaperSize = PaperSizePreset.Legal;
            else if (Math.Abs(portraitW - 612) < 4 && Math.Abs(portraitH - 792) < 4)
                settings.PaperSize = PaperSizePreset.Letter;
            else
            {
                settings.PaperSize = PaperSizePreset.Custom;
                settings.CustomWidthPt = portraitW;
                settings.CustomHeightPt = portraitH;
            }
        }

        var pgMar = sectPr.GetFirstChild<PageMargin>();
        if (pgMar is not null)
        {
            if (pgMar.Top?.Value is int t) settings.MarginTopPt = Math.Max(18, t / 20.0);
            if (pgMar.Bottom?.Value is int b) settings.MarginBottomPt = Math.Max(18, b / 20.0);
            if (pgMar.Left?.Value is uint l) settings.MarginLeftPt = Math.Max(18, l / 20.0);
            if (pgMar.Right?.Value is uint r) settings.MarginRightPt = Math.Max(18, r / 20.0);
            if (pgMar.Header?.Value is uint hd) settings.HeaderMarginPt = hd / 20.0;
            if (pgMar.Footer?.Value is uint ft) settings.FooterMarginPt = ft / 20.0;
        }

        var hdrRef = sectPr.Elements<HeaderReference>().FirstOrDefault(h => h.Type?.Value == HeaderFooterValues.Default)
                     ?? sectPr.Elements<HeaderReference>().FirstOrDefault();
        if (hdrRef?.Id?.Value is { Length: > 0 } hId && mainPart.GetPartById(hId) is HeaderPart hPart)
        {
            settings.HeaderText = string.Concat(hPart.Header?.Descendants<Text>().Select(x => x.Text) ?? []);
        }

        var ftrRef = sectPr.Elements<FooterReference>().FirstOrDefault(f => f.Type?.Value == HeaderFooterValues.Default)
                     ?? sectPr.Elements<FooterReference>().FirstOrDefault();
        if (ftrRef?.Id?.Value is { Length: > 0 } fId && mainPart.GetPartById(fId) is FooterPart fPart)
        {
            settings.FooterText = string.Concat(fPart.Footer?.Descendants<Text>().Select(x => x.Text) ?? []);
        }
    }

    private static bool TryParseStandalonePageBreak(Paragraph p, int bodyIdx, out FlowPageBreakBlock block)
    {
        block = new FlowPageBreakBlock { SourceBodyElementIndex = bodyIdx };
        bool hasText = p.Descendants<Text>().Any(t => !string.IsNullOrEmpty(t.Text));
        if (hasText || p.Descendants<Drawing>().Any()) return false;
        return p.Descendants<Break>().Any(b => b.Type?.Value == BreakValues.Page);
    }

    private static bool TryParseStandaloneHorizontalRule(Paragraph p, int bodyIdx, out FlowHorizontalRuleBlock block)
    {
        block = new FlowHorizontalRuleBlock { SourceBodyElementIndex = bodyIdx };
        if (p.Descendants<Text>().Any(t => !string.IsNullOrEmpty(t.Text)) || p.Descendants<Drawing>().Any()) return false;
        var bottom = p.ParagraphProperties?.ParagraphBorders?.BottomBorder;
        if (bottom is null || bottom.Val?.Value == BorderValues.None) return false;
        block.ColorHex = FlowDocxHelpers.NormalizeColorHex(bottom.Color?.Value) ?? "#C6C6C6";
        block.ThicknessPt = bottom.Size?.Value is uint sz ? Math.Max(0.5, sz / 8.0) : 1.0;
        return true;
    }

    private static bool TryParseStandaloneImage(MainDocumentPart mainPart, Paragraph p, int bodyIdx, out FlowImageBlock img)
    {
        img = new FlowImageBlock { SourceBodyElementIndex = bodyIdx };
        if (p.Descendants<Text>().Any(t => !string.IsNullOrEmpty(t.Text))) return false;
        var drawings = p.Descendants<Drawing>().ToList();
        if (drawings.Count != 1) return false;

        var blip = drawings[0].Descendants<A.Blip>().FirstOrDefault();
        if (blip?.Embed?.Value is not { Length: > 0 } relId) return false;
        if (mainPart.TryGetPartById(relId, out var part) && part is ImagePart imagePart)
        {
            using var stream = imagePart.GetStream();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            img.ImageBytes = ms.ToArray();
            img.MimeType = imagePart.ContentType ?? "image/png";
            img.RelationshipId = relId;

            var extent = drawings[0].Descendants<DW.Extent>().FirstOrDefault();
            if (extent?.Cx?.Value is long cx && extent.Cy?.Value is long cy && cx > 0 && cy > 0)
            {
                img.WidthPt = cx / 12700.0;
                img.HeightPt = cy / 12700.0;
            }
            var docProps = drawings[0].Descendants<DW.DocProperties>().FirstOrDefault();
            img.AltText = docProps?.Description?.Value ?? docProps?.Name?.Value ?? string.Empty;
            img.Alignment = FlowDocxHelpers.ParseAlignment(p.ParagraphProperties?.Justification);
            return img.ImageBytes.Length > 0;
        }
        return false;
    }

    private static FlowParagraphBlock ParseParagraph(
        Paragraph p,
        int bodyIdx,
        Dictionary<(int NumId, int Level), bool> numberingFormats,
        Dictionary<string, string> hyperlinkMap,
        HashSet<string> detectedUnsupported)
    {
        var pPr = p.ParagraphProperties;
        var block = new FlowParagraphBlock
        {
            SourceBodyElementIndex = bodyIdx,
            OriginalParagraphPropertiesXml = pPr?.OuterXml,
            StyleId = FlowStyleIds.Normalize(pPr?.ParagraphStyleId?.Val?.Value),
            Alignment = FlowDocxHelpers.ParseAlignment(pPr?.Justification),
            KeepWithNext = pPr?.KeepNext is { } kn && (kn.Val is null || kn.Val.Value),
            ShadingHex = FlowDocxHelpers.NormalizeColorHex(pPr?.Shading?.Fill?.Value),
            BorderBottomHex = pPr?.ParagraphBorders?.BottomBorder is { } bb && bb.Val?.Value != BorderValues.None
                ? FlowDocxHelpers.NormalizeColorHex(bb.Color?.Value) ?? "#C6C6C6"
                : null
        };

        var sp = pPr?.SpacingBetweenLines;
        if (sp is not null)
        {
            if (sp.Before?.Value is { } bef && double.TryParse(bef, out double befTw)) block.SpaceBeforePt = befTw / 20.0;
            if (sp.After?.Value is { } aft && double.TryParse(aft, out double aftTw)) block.SpaceAfterPt = aftTw / 20.0;
            if (sp.Line?.Value is { } ln && double.TryParse(ln, out double lnVal) && lnVal > 0)
                block.LineSpacing = sp.LineRule?.Value == LineSpacingRuleValues.Exact ? Math.Max(0.9, lnVal / 240.0) : Math.Clamp(lnVal / 240.0, 0.9, 3.0);
        }

        var ind = pPr?.Indentation;
        if (ind is not null)
        {
            if (ind.Left?.Value is { } l && double.TryParse(l, out double lTw)) block.LeftIndentPt = Math.Max(0, lTw / 20.0);
            if (ind.Right?.Value is { } r && double.TryParse(r, out double rTw)) block.RightIndentPt = Math.Max(0, rTw / 20.0);
            if (ind.FirstLine?.Value is { } fl && double.TryParse(fl, out double flTw)) block.FirstLineIndentPt = flTw / 20.0;
            else if (ind.Hanging?.Value is { } h && double.TryParse(h, out double hTw)) block.FirstLineIndentPt = -hTw / 20.0;
        }

        if (block.StyleId == FlowStyleIds.Normal && pPr?.NumberingProperties?.NumberingId?.Val?.Value is int numId)
        {
            int level = Math.Clamp(pPr.NumberingProperties.NumberingLevelReference?.Val?.Value ?? 0, 0, 5);
            bool ordered = numberingFormats.TryGetValue((numId, level), out bool o)
                || numberingFormats.TryGetValue((numId, 0), out o) ? o : false;
            block.ListKind = ordered ? FlowListKind.Numbered : FlowListKind.Bullet;
            block.ListLevel = level;
        }

        bool hasNonText = false;
        void ScanUnsupported(OpenXmlElement el)
        {
            foreach (var d in el.Descendants())
            {
                switch (d)
                {
                    case Drawing:
                    case Picture:
                    case EmbeddedObject:
                        hasNonText = true; detectedUnsupported.Add("embedded images/drawings"); break;
                    case CommentRangeStart:
                    case CommentReference:
                        hasNonText = true; detectedUnsupported.Add("comments"); break;
                    case InsertedRun:
                    case DeletedRun:
                        hasNonText = true; detectedUnsupported.Add("track changes"); break;
                    case FieldChar:
                        hasNonText = true; detectedUnsupported.Add("complex fields"); break;
                }
            }
        }

        foreach (var child in p.ChildElements)
        {
            if (child is ParagraphProperties or BookmarkStart or BookmarkEnd or CommentRangeEnd) continue;
            if (child is CommentRangeStart) { hasNonText = true; detectedUnsupported.Add("comments"); continue; }

            if (child is Run r)
            {
                ScanUnsupported(r);
                if (TryParseRun(r, null, out var parsed)) block.Runs.Add(parsed);
            }
            else if (child is Hyperlink link)
            {
                string? uri = link.Id?.Value is { Length: > 0 } rId && hyperlinkMap.TryGetValue(rId, out var u)
                    ? u : (link.Anchor?.Value is { Length: > 0 } anc ? "#" + anc : null);
                foreach (var lr in link.Elements<Run>())
                {
                    ScanUnsupported(lr);
                    if (TryParseRun(lr, uri, out var parsed)) block.Runs.Add(parsed);
                }
            }
            else if (child is InsertedRun or DeletedRun)
            {
                hasNonText = true;
                detectedUnsupported.Add("track changes");
                if (child is InsertedRun)
                {
                    foreach (var ir in child.Elements<Run>())
                    {
                        if (TryParseRun(ir, null, out var parsed)) block.Runs.Add(parsed);
                    }
                }
            }
            else
            {
                hasNonText = true;
                ScanUnsupported(child);
                detectedUnsupported.Add(child.LocalName);
            }
        }

        block.HasEmbeddedNonTextElements = hasNonText;
        return block;
    }

    private static bool TryParseRun(Run r, string? hyperlinkUri, out FlowRun parsed)
    {
        var sb = new StringBuilder();
        bool hasText = false;
        foreach (var rc in r.ChildElements)
        {
            if (rc is Text t) { sb.Append(t.Text); hasText = true; }
            else if (rc is Break brk && brk.Type?.Value != BreakValues.Page) { sb.Append('\n'); hasText = true; }
            else if (rc is TabChar) { sb.Append('\t'); hasText = true; }
        }

        if (!hasText && (r.Descendants<Drawing>().Any() || r.Descendants<Picture>().Any()))
        {
            parsed = new FlowRun();
            return false;
        }

        var rPr = r.RunProperties;
        double? fontSizePt = null;
        if (rPr?.FontSize?.Val?.Value is { } sz && double.TryParse(sz, NumberStyles.Float, CultureInfo.InvariantCulture, out double hp))
            fontSizePt = Math.Clamp(hp * 0.5, 6, 96);

        var vert = rPr?.VerticalTextAlignment?.Val?.Value;
        parsed = new FlowRun
        {
            Text = sb.ToString(),
            FontFamily = rPr?.RunFonts?.Ascii?.Value ?? rPr?.RunFonts?.HighAnsi?.Value,
            FontSizePt = fontSizePt,
            IsBold = rPr?.Bold is { } b && (b.Val is null || b.Val.Value),
            IsItalic = rPr?.Italic is { } it && (it.Val is null || it.Val.Value),
            UnderlineStyle = FlowDocxHelpers.ParseUnderline(rPr?.Underline),
            IsStrikethrough = rPr?.Strike is { } st && (st.Val is null || st.Val.Value),
            IsSuperscript = vert == VerticalPositionValues.Superscript,
            IsSubscript = vert == VerticalPositionValues.Subscript,
            ForegroundHex = FlowDocxHelpers.NormalizeColorHex(rPr?.Color?.Val?.Value),
            HighlightHex = FlowDocxHelpers.HighlightValueToHex(rPr?.Highlight?.Val?.Value),
            HyperlinkUri = hyperlinkUri,
            OriginalRunPropertiesXml = rPr?.OuterXml
        };
        return hasText || parsed.Text.Length > 0;
    }

    private static FlowTableBlock ParseTable(
        Table tbl,
        int bodyIdx,
        Dictionary<(int, int), bool> numberingFormats,
        Dictionary<string, string> hyperlinkMap,
        HashSet<string> detectedUnsupported)
    {
        bool hasNonText = tbl.Descendants<Drawing>().Any() || tbl.Descendants<Picture>().Any();
        if (hasNonText) detectedUnsupported.Add("embedded images/drawings");

        var block = new FlowTableBlock
        {
            SourceBodyElementIndex = bodyIdx,
            HasEmbeddedNonTextElements = hasNonText,
            OriginalTablePropertiesXml = tbl.GetFirstChild<TableProperties>()?.OuterXml,
            BorderColorHex = FlowDocxHelpers.NormalizeColorHex(
                tbl.GetFirstChild<TableProperties>()?.TableBorders?.TopBorder?.Color?.Value) ?? "#C6C6C6"
        };

        var grid = tbl.GetFirstChild<TableGrid>();
        if (grid is not null)
        {
            foreach (var gc in grid.Elements<GridColumn>())
            {
                if (gc.Width?.Value is { } w && double.TryParse(w, out double tw) && tw > 0)
                    block.ColumnWidthsPt.Add(tw / 20.0);
            }
        }

        foreach (var tr in tbl.Elements<TableRow>())
        {
            var row = new FlowTableRow();
            foreach (var tc in tr.Elements<TableCell>())
            {
                var tcPr = tc.TableCellProperties;
                var cell = new FlowTableCell
                {
                    ShadingHex = FlowDocxHelpers.NormalizeColorHex(tcPr?.Shading?.Fill?.Value),
                    ColumnSpan = tcPr?.GridSpan?.Val?.Value ?? 1,
                    OriginalCellPropertiesXml = tcPr?.OuterXml,
                    Paragraphs = []
                };
                foreach (var cp in tc.Elements<Paragraph>())
                {
                    cell.Paragraphs.Add(ParseParagraph(cp, -1, numberingFormats, hyperlinkMap, detectedUnsupported));
                }
                if (cell.Paragraphs.Count == 0) cell.Paragraphs.Add(new FlowParagraphBlock());
                row.Cells.Add(cell);
            }
            if (row.Cells.Count > 0) block.Rows.Add(row);
        }

        if (block.Rows.Count == 0)
        {
            block.Rows.Add(new FlowTableRow { Cells = [new FlowTableCell(), new FlowTableCell()] });
        }

        int maxCols = block.Rows.Max(r => r.Cells.Count);
        foreach (var r in block.Rows)
        {
            while (r.Cells.Count < maxCols) r.Cells.Add(new FlowTableCell());
        }
        return block;
    }

    private static Dictionary<(int NumId, int Level), bool> ReadNumberingFormats(NumberingDefinitionsPart? part)
    {
        var map = new Dictionary<(int, int), bool>();
        if (part?.Numbering is null) return map;

        var abstractMap = new Dictionary<(int AbsId, int Level), bool>();
        foreach (var abs in part.Numbering.Elements<AbstractNum>())
        {
            if (abs.AbstractNumberId?.Value is not int absId) continue;
            foreach (var lvl in abs.Elements<Level>())
            {
                int lIdx = lvl.LevelIndex?.Value ?? 0;
                var fmt = lvl.NumberingFormat?.Val?.Value;
                abstractMap[(absId, lIdx)] = fmt is not null && fmt != NumberFormatValues.Bullet;
            }
        }

        foreach (var inst in part.Numbering.Elements<NumberingInstance>())
        {
            if (inst.NumberID?.Value is not int numId || inst.AbstractNumId?.Val?.Value is not int absId) continue;
            for (int l = 0; l <= 5; l++)
            {
                if (abstractMap.TryGetValue((absId, l), out bool ordered))
                    map[(numId, l)] = ordered;
            }
        }
        return map;
    }

    private static Dictionary<string, string> BuildHyperlinkMap(MainDocumentPart? mainPart)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (mainPart is null) return map;
        foreach (var rel in mainPart.HyperlinkRelationships)
        {
            map[rel.Id] = rel.Uri.IsAbsoluteUri ? rel.Uri.AbsoluteUri : rel.Uri.OriginalString;
        }
        return map;
    }
}
