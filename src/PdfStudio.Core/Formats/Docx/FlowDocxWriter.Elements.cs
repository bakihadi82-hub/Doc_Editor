using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PdfStudio.Core.Documents.Flow;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace PdfStudio.Core.Formats.Docx;

public static partial class FlowDocxWriter
{
    private static Paragraph BuildParagraph(MainDocumentPart mainPart, FlowParagraphBlock block)
    {
        var p = new Paragraph();
        var pPr = new ParagraphProperties();
        ApplyParagraphProps(pPr, block);
        if (pPr.HasChildren) p.AppendChild(pPr);
        foreach (var n in BuildInlineNodes(mainPart, block)) p.AppendChild(n);
        return p;
    }

    private static void UpdateParagraphInPlace(MainDocumentPart mainPart, Paragraph p, FlowParagraphBlock block)
    {
        bool propsChanged = block.BaselineSnapshot is not FlowParagraphBlock bp ||
                            !string.Equals(block.StyleId, bp.StyleId, StringComparison.OrdinalIgnoreCase) ||
                            block.Alignment != bp.Alignment ||
                            Math.Abs(block.LineSpacing - bp.LineSpacing) > 0.01 ||
                            Math.Abs(block.SpaceBeforePt - bp.SpaceBeforePt) > 0.1 ||
                            Math.Abs(block.SpaceAfterPt - bp.SpaceAfterPt) > 0.1 ||
                            Math.Abs(block.LeftIndentPt - bp.LeftIndentPt) > 0.1 ||
                            Math.Abs(block.RightIndentPt - bp.RightIndentPt) > 0.1 ||
                            Math.Abs(block.FirstLineIndentPt - bp.FirstLineIndentPt) > 0.1 ||
                            block.ListKind != bp.ListKind ||
                            block.ListLevel != bp.ListLevel ||
                            !string.Equals(block.ShadingHex, bp.ShadingHex, StringComparison.OrdinalIgnoreCase) ||
                            block.KeepWithNext != bp.KeepWithNext;
        if (propsChanged)
        {
            var pPr = p.ParagraphProperties ?? p.PrependChild(new ParagraphProperties());
            ApplyParagraphProps(pPr, block);
        }

        OpenXmlElement? anchor = null;
        var remove = new List<OpenXmlElement>();
        foreach (var child in p.ChildElements)
        {
            if (child is Run r && IsPureTextRun(r)) { anchor ??= child.PreviousSibling(); remove.Add(child); }
            else if (child is Hyperlink) { anchor ??= child.PreviousSibling(); remove.Add(child); }
            else if (child is Run mixed)
            {
                foreach (var te in mixed.ChildElements.Where(x => x is Text or Break or TabChar).ToList()) te.Remove();
            }
        }
        foreach (var node in remove) node.Remove();

        var inline = BuildInlineNodes(mainPart, block);
        if (anchor is not null && anchor.Parent == p)
        {
            var cur = anchor;
            foreach (var n in inline) { cur.InsertAfterSelf(n); cur = n; }
        }
        else if (p.ParagraphProperties is { } pr && pr.Parent == p)
        {
            OpenXmlElement cur = pr;
            foreach (var n in inline) { cur.InsertAfterSelf(n); cur = n; }
        }
        else
        {
            foreach (var n in inline) p.AppendChild(n);
        }
    }

    private static bool IsPureTextRun(Run r) =>
        !r.Descendants<Drawing>().Any() && !r.Descendants<Picture>().Any() &&
        !r.Descendants<EmbeddedObject>().Any() && !r.Descendants<CommentReference>().Any() &&
        !r.Descendants<FieldChar>().Any();

    private static void ApplyParagraphProps(ParagraphProperties pPr, FlowParagraphBlock b)
    {
        pPr.RemoveAllChildren<ParagraphStyleId>();
        pPr.RemoveAllChildren<NumberingProperties>();
        pPr.RemoveAllChildren<Justification>();
        pPr.RemoveAllChildren<SpacingBetweenLines>();
        pPr.RemoveAllChildren<Indentation>();
        pPr.RemoveAllChildren<Shading>();
        pPr.RemoveAllChildren<KeepNext>();

        if (!string.Equals(b.StyleId, FlowStyleIds.Normal, StringComparison.OrdinalIgnoreCase))
            pPr.ParagraphStyleId = new ParagraphStyleId { Val = FlowStyleIds.Normalize(b.StyleId) };
        if (b.ListKind != FlowListKind.None)
        {
            pPr.NumberingProperties = new NumberingProperties(
                new NumberingLevelReference { Val = Math.Clamp(b.ListLevel, 0, 5) },
                new NumberingId { Val = b.ListKind == FlowListKind.Numbered ? 102 : 101 });
        }
        if (b.Alignment != FlowTextAlignment.Left)
            pPr.Justification = new Justification { Val = FlowDocxHelpers.ToOpenXmlAlignment(b.Alignment) };

        pPr.SpacingBetweenLines = new SpacingBetweenLines
        {
            Before = Math.Round(b.SpaceBeforePt * 20).ToString(CultureInfo.InvariantCulture),
            After = Math.Round(b.SpaceAfterPt * 20).ToString(CultureInfo.InvariantCulture),
            Line = Math.Round(b.LineSpacing * 240).ToString(CultureInfo.InvariantCulture),
            LineRule = LineSpacingRuleValues.Auto
        };

        if (b.LeftIndentPt > 0.1 || b.RightIndentPt > 0.1 || Math.Abs(b.FirstLineIndentPt) > 0.1)
        {
            var ind = new Indentation();
            if (b.LeftIndentPt > 0.1) ind.Left = Math.Round(b.LeftIndentPt * 20).ToString(CultureInfo.InvariantCulture);
            if (b.RightIndentPt > 0.1) ind.Right = Math.Round(b.RightIndentPt * 20).ToString(CultureInfo.InvariantCulture);
            if (b.FirstLineIndentPt > 0.1) ind.FirstLine = Math.Round(b.FirstLineIndentPt * 20).ToString(CultureInfo.InvariantCulture);
            else if (b.FirstLineIndentPt < -0.1) ind.Hanging = Math.Round(-b.FirstLineIndentPt * 20).ToString(CultureInfo.InvariantCulture);
            pPr.Indentation = ind;
        }
        if (!string.IsNullOrWhiteSpace(b.ShadingHex))
            pPr.Shading = new Shading { Val = ShadingPatternValues.Clear, Fill = FlowDocxHelpers.StripHash(b.ShadingHex) };
        if (b.KeepWithNext) pPr.KeepNext = new KeepNext();
    }

    private static List<OpenXmlElement> BuildInlineNodes(MainDocumentPart mainPart, FlowParagraphBlock block)
    {
        var runs = block.Runs.Count > 0 ? block.Runs : [new FlowRun()];
        var nodes = new List<OpenXmlElement>(runs.Count);
        Hyperlink? activeLink = null;
        string? activeUri = null;
        foreach (var r in runs)
        {
            var wr = BuildRun(r);
            if (!string.IsNullOrWhiteSpace(r.HyperlinkUri))
            {
                if (activeLink is not null && string.Equals(activeUri, r.HyperlinkUri, StringComparison.Ordinal))
                    activeLink.AppendChild(wr);
                else
                {
                    activeLink = WrapHyperlink(mainPart, r.HyperlinkUri, wr);
                    activeUri = r.HyperlinkUri;
                    nodes.Add(activeLink);
                }
            }
            else { activeLink = null; activeUri = null; nodes.Add(wr); }
        }
        return nodes;
    }

    private static Hyperlink WrapHyperlink(MainDocumentPart mainPart, string uri, Run run)
    {
        if (uri.StartsWith('#') && uri.Length > 1) return new Hyperlink(run) { Anchor = uri[1..], History = true };
        if (Uri.TryCreate(uri, UriKind.RelativeOrAbsolute, out var target))
        {
            string key = target.IsAbsoluteUri ? target.AbsoluteUri : target.OriginalString;
            var rel = mainPart.HyperlinkRelationships.FirstOrDefault(r =>
                string.Equals(r.Uri.IsAbsoluteUri ? r.Uri.AbsoluteUri : r.Uri.OriginalString, key, StringComparison.Ordinal))
                ?? mainPart.AddHyperlinkRelationship(target, target.IsAbsoluteUri);
            return new Hyperlink(run) { Id = rel.Id, History = true };
        }
        return new Hyperlink(run) { Anchor = uri, History = true };
    }

    private static Run BuildRun(FlowRun m)
    {
        var run = new Run();
        bool hasOrig = !string.IsNullOrWhiteSpace(m.OriginalRunPropertiesXml);
        var rPr = hasOrig ? new RunProperties(m.OriginalRunPropertiesXml!) : new RunProperties();

        bool oBold = rPr.Bold is { } ob && (ob.Val is null || ob.Val.Value);
        bool oItalic = rPr.Italic is { } oi && (oi.Val is null || oi.Val.Value);
        var oUnder = FlowDocxHelpers.ParseUnderline(rPr.Underline);
        bool oStrike = rPr.Strike is { } os && (os.Val is null || os.Val.Value);
        var oVert = rPr.VerticalTextAlignment?.Val?.Value;
        bool oSuper = oVert == VerticalPositionValues.Superscript;
        bool oSub = oVert == VerticalPositionValues.Subscript;
        string? oColor = FlowDocxHelpers.NormalizeColorHex(rPr.Color?.Val?.Value);
        string? oHighlight = FlowDocxHelpers.HighlightValueToHex(rPr.Highlight?.Val?.Value);
        string? oFont = rPr.RunFonts?.Ascii?.Value;
        double? oSize = rPr.FontSize?.Val?.Value is { } sz && double.TryParse(sz, out double hp) ? hp * 0.5 : null;

        if (!hasOrig || oBold != m.IsBold) { rPr.RemoveAllChildren<Bold>(); if (m.IsBold) rPr.AppendChild(new Bold()); }
        if (!hasOrig || oItalic != m.IsItalic) { rPr.RemoveAllChildren<Italic>(); if (m.IsItalic) rPr.AppendChild(new Italic()); }
        if (!hasOrig || oUnder != m.UnderlineStyle) { rPr.RemoveAllChildren<Underline>(); if (m.IsUnderline) rPr.AppendChild(new Underline { Val = FlowDocxHelpers.ToOpenXmlUnderline(m.UnderlineStyle) }); }
        if (!hasOrig || oStrike != m.IsStrikethrough) { rPr.RemoveAllChildren<Strike>(); if (m.IsStrikethrough) rPr.AppendChild(new Strike()); }
        if (!hasOrig || !string.Equals(oFont, m.FontFamily, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(m.FontFamily))
            {
                rPr.RemoveAllChildren<RunFonts>();
                rPr.AppendChild(new RunFonts { Ascii = m.FontFamily, HighAnsi = m.FontFamily, ComplexScript = m.FontFamily });
            }
        }
        if (!hasOrig || Math.Abs((oSize ?? -1) - (m.FontSizePt ?? -1)) > 0.1)
        {
            if (m.FontSizePt is double fpt)
            {
                rPr.RemoveAllChildren<FontSize>();
                rPr.AppendChild(new FontSize { Val = Math.Round(fpt * 2).ToString(CultureInfo.InvariantCulture) });
            }
        }
        if (!hasOrig || !string.Equals(oColor, m.ForegroundHex, StringComparison.OrdinalIgnoreCase))
        {
            rPr.RemoveAllChildren<Color>();
            if (!string.IsNullOrWhiteSpace(m.ForegroundHex)) rPr.AppendChild(new Color { Val = FlowDocxHelpers.StripHash(m.ForegroundHex) });
        }
        if (!hasOrig || !string.Equals(oHighlight, m.HighlightHex, StringComparison.OrdinalIgnoreCase))
        {
            rPr.RemoveAllChildren<Highlight>();
            if (!string.IsNullOrWhiteSpace(m.HighlightHex)) rPr.AppendChild(new Highlight { Val = FlowDocxHelpers.HexToHighlightValue(m.HighlightHex) });
        }
        if (!hasOrig || oSuper != m.IsSuperscript || oSub != m.IsSubscript)
        {
            rPr.RemoveAllChildren<VerticalTextAlignment>();
            if (m.IsSuperscript || m.IsSubscript)
                rPr.AppendChild(new VerticalTextAlignment { Val = m.IsSuperscript ? VerticalPositionValues.Superscript : VerticalPositionValues.Subscript });
        }

        if (rPr.HasChildren) run.AppendChild(rPr);

        string norm = (m.Text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        string[] lines = norm.Split('\n');
        for (int li = 0; li < lines.Length; li++)
        {
            if (li > 0) run.AppendChild(new Break());
            string[] tabs = lines[li].Split('\t');
            for (int ti = 0; ti < tabs.Length; ti++)
            {
                if (ti > 0) run.AppendChild(new TabChar());
                if (tabs[ti].Length > 0 || (lines.Length == 1 && tabs.Length == 1))
                    run.AppendChild(new Text(tabs[ti]) { Space = SpaceProcessingModeValues.Preserve });
            }
        }
        return run;
    }

    private static Paragraph BuildImageParagraph(MainDocumentPart mainPart, FlowImageBlock img)
    {
        var partType = img.MimeType.ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" => ImagePartType.Jpeg,
            "image/bmp" => ImagePartType.Bmp,
            "image/gif" => ImagePartType.Gif,
            _ => ImagePartType.Png
        };
        var imagePart = mainPart.AddImagePart(partType);
        using (var ms = new MemoryStream(img.ImageBytes, writable: false)) imagePart.FeedData(ms);
        string relId = mainPart.GetIdOfPart(imagePart);
        img.RelationshipId = relId;

        long cx = (long)Math.Round(img.WidthPt * 12700);
        long cy = (long)Math.Round(img.HeightPt * 12700);
        var drawing = new Drawing(new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy },
            new DW.DocProperties { Id = (uint)Random.Shared.Next(1, 99999), Name = string.IsNullOrEmpty(img.AltText) ? "Image" : img.AltText, Description = img.AltText },
            new A.Graphic(new A.GraphicData(new PIC.Picture(
                new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = 1U, Name = "Picture" }, new PIC.NonVisualPictureDrawingProperties()),
                new PIC.BlipFill(new A.Blip { Embed = relId }, new A.Stretch(new A.FillRectangle())),
                new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                    new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })));

        return new Paragraph(
            new ParagraphProperties(new Justification { Val = FlowDocxHelpers.ToOpenXmlAlignment(img.Alignment) }),
            new Run(drawing));
    }

    private static void UpdateTableInPlace(MainDocumentPart mainPart, Table tbl, FlowTableBlock block)
    {
        var baseRows = (block.BaselineSnapshot as FlowTableBlock)?.Rows;
        var existingRows = tbl.Elements<TableRow>().ToList();
        for (int r = 0; r < block.Rows.Count; r++)
        {
            var mRow = block.Rows[r];
            var tr = r < existingRows.Count ? existingRows[r] : tbl.AppendChild(new TableRow());
            var eCells = tr.Elements<TableCell>().ToList();
            for (int c = 0; c < mRow.Cells.Count; c++)
            {
                var mCell = mRow.Cells[c];
                bool unmodified = baseRows is not null && r < baseRows.Count && c < baseRows[r].Cells.Count && mCell.ContentEquals(baseRows[r].Cells[c]);
                if (c < eCells.Count)
                {
                    if (unmodified) continue;
                    UpdateCellInPlace(mainPart, eCells[c], mCell);
                }
                else tr.AppendChild(BuildTableCell(mainPart, mCell));
            }
            for (int c = eCells.Count - 1; c >= mRow.Cells.Count; c--) eCells[c].Remove();
        }
        for (int r = existingRows.Count - 1; r >= block.Rows.Count; r--) existingRows[r].Remove();
    }

    private static void UpdateCellInPlace(MainDocumentPart mainPart, TableCell tc, FlowTableCell cell)
    {
        var preservedPPr = tc.Elements<Paragraph>().FirstOrDefault()?.ParagraphProperties?.CloneNode(true);
        var preservedRPr = tc.Elements<Paragraph>().FirstOrDefault()?.Elements<Run>().FirstOrDefault()?.RunProperties?.CloneNode(true);
        foreach (var op in tc.Elements<Paragraph>().ToList()) op.Remove();

        if (!string.IsNullOrWhiteSpace(cell.ShadingHex))
        {
            var tcPr = tc.TableCellProperties ?? tc.PrependChild(new TableCellProperties());
            tcPr.RemoveAllChildren<Shading>();
            tcPr.AppendChild(new Shading { Val = ShadingPatternValues.Clear, Fill = FlowDocxHelpers.StripHash(cell.ShadingHex) });
        }

        for (int i = 0; i < cell.Paragraphs.Count; i++)
        {
            var fp = cell.Paragraphs[i];
            if (fp.Runs.Count <= 1 && preservedRPr is not null && string.IsNullOrEmpty(fp.Runs.FirstOrDefault()?.OriginalRunPropertiesXml))
            {
                var p = new Paragraph();
                if (i == 0 && preservedPPr is not null) p.AppendChild(preservedPPr);
                var run = new Run(preservedRPr.CloneNode(true), new Text(fp.PlainText) { Space = SpaceProcessingModeValues.Preserve });
                p.AppendChild(run);
                tc.AppendChild(p);
            }
            else tc.AppendChild(BuildParagraph(mainPart, fp));
        }
    }

    private static Table BuildTable(MainDocumentPart mainPart, FlowTableBlock block)
    {
        string borderHex = FlowDocxHelpers.StripHash(block.BorderColorHex ?? "#C6C6C6");
        var tbl = new Table(new TableProperties(new TableBorders(
            new TopBorder { Val = BorderValues.Single, Size = 4, Color = borderHex },
            new BottomBorder { Val = BorderValues.Single, Size = 4, Color = borderHex },
            new LeftBorder { Val = BorderValues.Single, Size = 4, Color = borderHex },
            new RightBorder { Val = BorderValues.Single, Size = 4, Color = borderHex },
            new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = borderHex },
            new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = borderHex })));
        if (block.ColumnWidthsPt.Count > 0)
        {
            var grid = new TableGrid();
            foreach (double w in block.ColumnWidthsPt)
                grid.AppendChild(new GridColumn { Width = Math.Round(w * 20).ToString(CultureInfo.InvariantCulture) });
            tbl.AppendChild(grid);
        }
        foreach (var r in block.Rows)
        {
            var tr = new TableRow();
            foreach (var c in r.Cells) tr.AppendChild(BuildTableCell(mainPart, c));
            tbl.AppendChild(tr);
        }
        return tbl;
    }

    private static TableCell BuildTableCell(MainDocumentPart mainPart, FlowTableCell cell)
    {
        var tc = new TableCell();
        if (!string.IsNullOrWhiteSpace(cell.ShadingHex) || cell.ColumnSpan > 1)
        {
            var tcPr = new TableCellProperties();
            if (!string.IsNullOrWhiteSpace(cell.ShadingHex))
                tcPr.Shading = new Shading { Val = ShadingPatternValues.Clear, Fill = FlowDocxHelpers.StripHash(cell.ShadingHex) };
            if (cell.ColumnSpan > 1) tcPr.GridSpan = new GridSpan { Val = cell.ColumnSpan };
            tc.AppendChild(tcPr);
        }
        foreach (var p in cell.Paragraphs) tc.AppendChild(BuildParagraph(mainPart, p));
        if (!tc.Elements<Paragraph>().Any()) tc.AppendChild(new Paragraph());
        return tc;
    }
}
