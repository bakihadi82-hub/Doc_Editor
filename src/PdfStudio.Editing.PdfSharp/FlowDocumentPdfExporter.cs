using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.Editing.PdfSharp;

/// <summary>
/// Renders a <see cref="FlowDocument"/> to PDF honoring page size, orientation, margins,
/// headers/footers, mixed inline run styling, alignment, spacing, nested lists, tables,
/// inline images, page breaks, and horizontal rules.
/// </summary>
public static class FlowDocumentPdfExporter
{
    public static Task ExportAsync(FlowDocument document, string targetPdfPath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            EncodingBootstrap.EnsureRegistered();
            string dir = Path.GetDirectoryName(targetPdfPath) ?? ".";
            Directory.CreateDirectory(dir);
            string tempPath = Path.Combine(dir, $".{Path.GetFileName(targetPdfPath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                using (var pdf = new PdfDocument())
                {
                    RenderFlowDocument(pdf, document, ct);
                    if (pdf.PageCount == 0) pdf.AddPage();
                    pdf.Save(tempPath);
                }

                var info = new FileInfo(tempPath);
                if (!info.Exists || info.Length == 0)
                    throw new IOException("Atomic FlowDocument PDF export verification failed.");
                File.Move(tempPath, targetPdfPath, overwrite: true);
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

    private static void RenderFlowDocument(PdfDocument pdf, FlowDocument doc, CancellationToken ct)
    {
        var ps = doc.PageSettings;
        double pageW = ps.PageWidthPt;
        double pageH = ps.PageHeightPt;
        double marginL = ps.MarginLeftPt;
        double marginR = ps.MarginRightPt;
        double marginT = ps.MarginTopPt;
        double marginB = ps.MarginBottomPt;
        double usableW = Math.Max(72, pageW - marginL - marginR);
        double maxY = pageH - marginB;

        var pages = new List<PdfPage>();
        PdfPage? currentPage = null;
        XGraphics? gfx = null;
        double y = marginT;

        void NewPage()
        {
            gfx?.Dispose();
            currentPage = pdf.AddPage();
            currentPage.Width = pageW;
            currentPage.Height = pageH;
            pages.Add(currentPage);
            gfx = XGraphics.FromPdfPage(currentPage);
            y = marginT;
        }

        void EnsureSpace(double needed)
        {
            if (currentPage is null || gfx is null) { NewPage(); return; }
            if (y + needed > maxY && y > marginT + 4) NewPage();
        }

        NewPage();
        var listCounters = new int[6];

        foreach (var block in doc.Blocks)
        {
            ct.ThrowIfCancellationRequested();
            switch (block)
            {
                case FlowPageBreakBlock:
                    Array.Clear(listCounters);
                    NewPage();
                    break;

                case FlowHorizontalRuleBlock hr:
                    Array.Clear(listCounters);
                    EnsureSpace(14);
                    y += 6;
                    var hrPen = new XPen(ParseColor(hr.ColorHex, XColor.FromArgb(198, 198, 198)), Math.Max(0.5, hr.ThicknessPt));
                    gfx!.DrawLine(hrPen, marginL, y, marginL + usableW, y);
                    y += 8;
                    break;

                case FlowImageBlock img when img.ImageBytes.Length > 0:
                    Array.Clear(listCounters);
                    double drawW = Math.Min(usableW, Math.Max(16, img.WidthPt));
                    double ratio = img.WidthPt > 0 ? img.HeightPt / img.WidthPt : 0.75;
                    double drawH = Math.Min(Math.Max(72, ps.ContentHeightPt - 12), Math.Max(16, drawW * ratio));
                    EnsureSpace(drawH + 8);
                    double ix = img.Alignment switch
                    {
                        FlowTextAlignment.Center => marginL + (usableW - drawW) * 0.5,
                        FlowTextAlignment.Right => marginL + usableW - drawW,
                        _ => marginL
                    };
                    using (var xImg = XImage.FromStream(() => new MemoryStream(img.ImageBytes, writable: false)))
                    {
                        gfx!.DrawImage(xImg, ix, y, drawW, drawH);
                    }
                    y += drawH + 8;
                    break;

                case FlowTableBlock tbl when tbl.Rows.Count > 0:
                    Array.Clear(listCounters);
                    RenderTable(tbl, doc.StyleSheet, marginL, usableW, ref y, EnsureSpace, () => gfx!);
                    y += 8;
                    break;

                case FlowParagraphBlock para:
                    string? marker = null;
                    if (para.ListKind == FlowListKind.Bullet)
                    {
                        marker = (para.ListLevel % 3) switch { 1 => "◦", 2 => "▪", _ => "•" };
                        Array.Clear(listCounters);
                    }
                    else if (para.ListKind == FlowListKind.Numbered)
                    {
                        int lvl = Math.Clamp(para.ListLevel, 0, 5);
                        listCounters[lvl]++;
                        for (int k = lvl + 1; k < listCounters.Length; k++) listCounters[k] = 0;
                        marker = $"{listCounters[lvl]}.";
                    }
                    else Array.Clear(listCounters);

                    RenderParagraph(para, doc.StyleSheet, marker, marginL, usableW, ref y, EnsureSpace, () => gfx!);
                    break;
            }
        }

        gfx?.Dispose();

        // Draw headers and footers across all pages.
        if (!string.IsNullOrWhiteSpace(ps.HeaderText) || !string.IsNullOrWhiteSpace(ps.FooterText) || ps.ShowPageNumbers)
        {
            var hfFont = new XFont("Arial", 9, XFontStyle.Regular);
            var hfBrush = new XSolidBrush(XColor.FromArgb(92, 92, 92));
            for (int i = 0; i < pages.Count; i++)
            {
                using var hg = XGraphics.FromPdfPage(pages[i]);
                if (!string.IsNullOrWhiteSpace(ps.HeaderText))
                {
                    hg.DrawString(ps.HeaderText, hfFont, hfBrush,
                        new XRect(marginL, Math.Max(12, ps.HeaderMarginPt * 0.5), usableW, 18),
                        XStringFormats.TopLeft);
                }
                string footer = !string.IsNullOrWhiteSpace(ps.FooterText) ? ps.FooterText : string.Empty;
                if (ps.ShowPageNumbers)
                {
                    string pg = $"Page {i + 1} of {pages.Count}";
                    if (!string.IsNullOrEmpty(footer))
                    {
                        hg.DrawString(footer, hfFont, hfBrush,
                            new XRect(marginL, pageH - Math.Max(24, ps.FooterMarginPt), usableW, 16),
                            XStringFormats.TopLeft);
                    }
                    hg.DrawString(pg, hfFont, hfBrush,
                        new XRect(marginL, pageH - Math.Max(24, ps.FooterMarginPt), usableW, 16),
                        XStringFormats.TopRight);
                }
                else if (!string.IsNullOrEmpty(footer))
                {
                    hg.DrawString(footer, hfFont, hfBrush,
                        new XRect(marginL, pageH - Math.Max(24, ps.FooterMarginPt), usableW, 16),
                        XStringFormats.TopLeft);
                }
            }
        }
    }

    private static void RenderParagraph(
        FlowParagraphBlock p,
        FlowStyleSheet styles,
        string? listMarker,
        double marginL,
        double usableW,
        ref double y,
        Action<double> ensureSpace,
        Func<XGraphics> getGfx)
    {
        var st = styles.Resolve(p.StyleId);
        double listIndent = p.ListKind != FlowListKind.None ? 18.0 * (Math.Clamp(p.ListLevel, 0, 5) + 1) : 0;
        double leftPad = marginL + Math.Max(st.LeftIndentPt, p.LeftIndentPt) + listIndent;
        double rightPad = Math.Max(0, p.RightIndentPt);
        double availW = Math.Max(48, usableW - (leftPad - marginL) - rightPad);

        var tokens = BuildStyledTokens(p, st);
        double baseSize = p.Runs.Count > 0 && p.Runs[0].FontSizePt is double sz ? sz : st.FontSizePt;
        double lineH = Math.Max(baseSize * Math.Max(1.0, p.LineSpacing) * 1.18, 12);

        y += Math.Max(0, p.SpaceBeforePt > 0 ? p.SpaceBeforePt : st.SpaceBeforePt);
        if (p.KeepWithNext || st.KeepWithNext) ensureSpace(lineH * 2.2);

        var lines = WrapTokens(getGfx(), tokens, availW);
        if (lines.Count == 0) lines.Add([]);

        for (int li = 0; li < lines.Count; li++)
        {
            ensureSpace(lineH);
            var gfx = getGfx();
            var line = lines[li];
            double firstIndent = li == 0 ? p.FirstLineIndentPt : 0;
            double drawW = Math.Max(24, availW - firstIndent);
            double lineWidth = line.Sum(t => MeasureToken(gfx, t));

            if (li == 0 && !string.IsNullOrEmpty(listMarker))
            {
                var mFont = SafeFont(st.FontFamily, st.FontSizePt, false, false);
                gfx.DrawString(listMarker, mFont, XBrushes.Black,
                    new XRect(leftPad - 16, y, 14, lineH), XStringFormats.TopLeft);
            }

            if (li == 0 && !string.IsNullOrWhiteSpace(p.ShadingHex ?? st.ShadingHex))
            {
                var bg = ParseColor(p.ShadingHex ?? st.ShadingHex, XColors.WhiteSmoke);
                gfx.DrawRectangle(new XSolidBrush(bg), leftPad - 2, y, availW + 4, lineH * lines.Count);
            }

            if (li == 0 && !string.IsNullOrWhiteSpace(st.BorderLeftHex))
            {
                var bp = new XPen(ParseColor(st.BorderLeftHex, XColors.SteelBlue), 2.0);
                gfx.DrawLine(bp, leftPad - 8, y, leftPad - 8, y + lineH * lines.Count);
            }

            double x = leftPad + firstIndent;
            if (p.Alignment == FlowTextAlignment.Center) x += Math.Max(0, (drawW - lineWidth) * 0.5);
            else if (p.Alignment == FlowTextAlignment.Right) x += Math.Max(0, drawW - lineWidth);

            foreach (var tok in line)
            {
                double tw = MeasureToken(gfx, tok);
                double drawSize = tok.IsSuper || tok.IsSub ? tok.FontSize * 0.68 : tok.FontSize;
                double yOff = tok.IsSuper ? -tok.FontSize * 0.18 : tok.IsSub ? tok.FontSize * 0.22 : 0;
                if (!string.IsNullOrWhiteSpace(tok.HighlightHex))
                {
                    gfx.DrawRectangle(new XSolidBrush(ParseColor(tok.HighlightHex, XColors.Yellow)), x, y, tw, lineH * 0.92);
                }
                var font = SafeFont(tok.FontFamily, drawSize, tok.Bold, tok.Italic);
                var brush = new XSolidBrush(ParseColor(tok.ColorHex, XColors.Black));
                gfx.DrawString(tok.Text, font, brush, new XPoint(x, y + tok.FontSize + yOff));
                if (tok.Underline)
                    gfx.DrawLine(new XPen(ParseColor(tok.ColorHex, XColors.Black), 0.7), x, y + tok.FontSize + 1.5, x + tw, y + tok.FontSize + 1.5);
                if (tok.Strike)
                    gfx.DrawLine(new XPen(ParseColor(tok.ColorHex, XColors.Black), 0.7), x, y + tok.FontSize * 0.62, x + tw, y + tok.FontSize * 0.62);
                x += tw;
            }

            y += lineH;
        }

        y += Math.Max(0, p.SpaceAfterPt > 0 ? p.SpaceAfterPt : st.SpaceAfterPt);
    }

    private static void RenderTable(
        FlowTableBlock tbl,
        FlowStyleSheet styles,
        double marginL,
        double usableW,
        ref double y,
        Action<double> ensureSpace,
        Func<XGraphics> getGfx)
    {
        int cols = Math.Max(1, tbl.ColumnCount);
        double colW = usableW / cols;
        var font = SafeFont("Arial", 9.5, false, false);
        var borderPen = new XPen(ParseColor(tbl.BorderColorHex, XColor.FromArgb(180, 185, 195)), 0.6);

        foreach (var row in tbl.Rows)
        {
            double rowH = 22;
            ensureSpace(rowH);
            var gfx = getGfx();
            for (int c = 0; c < cols; c++)
            {
                double x = marginL + c * colW;
                var cell = c < row.Cells.Count ? row.Cells[c] : null;
                if (!string.IsNullOrWhiteSpace(cell?.ShadingHex))
                    gfx.DrawRectangle(new XSolidBrush(ParseColor(cell.ShadingHex, XColors.WhiteSmoke)), x, y, colW, rowH);
                gfx.DrawRectangle(borderPen, x, y, colW, rowH);
                if (cell is not null)
                {
                    var text = cell.Text.Replace('\n', ' ');
                    gfx.DrawString(text, font, XBrushes.Black, new XRect(x + 4, y + 2, colW - 8, rowH - 4), XStringFormats.CenterLeft);
                }
            }
            y += rowH;
        }
    }

    private sealed record StyledToken(string Text, string FontFamily, double FontSize, bool Bold, bool Italic, bool Underline, bool Strike, bool IsSuper, bool IsSub, string ColorHex, string? HighlightHex);

    private static List<StyledToken> BuildStyledTokens(FlowParagraphBlock p, FlowParagraphStyle st)
    {
        var tokens = new List<StyledToken>();
        foreach (var run in p.Runs)
        {
            string ff = run.FontFamily ?? st.FontFamily;
            double fs = run.FontSizePt ?? st.FontSizePt;
            bool b = run.IsBold || st.IsBold;
            bool it = run.IsItalic || st.IsItalic;
            string col = run.ForegroundHex ?? st.ForegroundHex;
            string normalized = (run.Text ?? string.Empty).Replace("\r\n", "\n");
            foreach (string part in SplitPreservingSpacesAndBreaks(normalized))
            {
                tokens.Add(new StyledToken(part, ff, fs, b, it, run.IsUnderline, run.IsStrikethrough, run.IsSuperscript, run.IsSubscript, col, run.HighlightHex));
            }
        }
        return tokens;
    }

    private static IEnumerable<string> SplitPreservingSpacesAndBreaks(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] == '\n') { yield return "\n"; i++; continue; }
            int start = i;
            bool ws = char.IsWhiteSpace(text[i]);
            while (i < text.Length && text[i] != '\n' && char.IsWhiteSpace(text[i]) == ws) i++;
            yield return text[start..i];
        }
    }

    private static List<List<StyledToken>> WrapTokens(XGraphics gfx, List<StyledToken> tokens, double maxW)
    {
        var lines = new List<List<StyledToken>>();
        var cur = new List<StyledToken>();
        double curW = 0;

        foreach (var tok in tokens)
        {
            if (tok.Text == "\n") { lines.Add(cur); cur = []; curW = 0; continue; }
            double tw = MeasureToken(gfx, tok);
            if (cur.Count > 0 && curW + tw > maxW && !string.IsNullOrWhiteSpace(tok.Text))
            {
                lines.Add(cur);
                cur = [];
                curW = 0;
            }
            cur.Add(tok);
            curW += tw;
        }
        if (cur.Count > 0) lines.Add(cur);
        return lines;
    }

    private static double MeasureToken(XGraphics gfx, StyledToken tok)
    {
        double sz = tok.IsSuper || tok.IsSub ? tok.FontSize * 0.68 : tok.FontSize;
        var font = SafeFont(tok.FontFamily, sz, tok.Bold, tok.Italic);
        return gfx.MeasureString(tok.Text.Replace(' ', 'n'), font).Width;
    }

    private static XFont SafeFont(string family, double sizePt, bool bold, bool italic)
    {
        var style = (bold, italic) switch
        {
            (true, true) => XFontStyle.BoldItalic,
            (true, false) => XFontStyle.Bold,
            (false, true) => XFontStyle.Italic,
            _ => XFontStyle.Regular
        };
        try { return new XFont(family, Math.Max(6, sizePt), style); }
        catch { return new XFont("Arial", Math.Max(6, sizePt), style); }
    }

    private static XColor ParseColor(string? hex, XColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        string clean = hex.Trim().TrimStart('#');
        if (clean.Length != 6) return fallback;
        try
        {
            return XColor.FromArgb(
                Convert.ToByte(clean[..2], 16),
                Convert.ToByte(clean.Substring(2, 2), 16),
                Convert.ToByte(clean.Substring(4, 2), 16));
        }
        catch { return fallback; }
    }
}
