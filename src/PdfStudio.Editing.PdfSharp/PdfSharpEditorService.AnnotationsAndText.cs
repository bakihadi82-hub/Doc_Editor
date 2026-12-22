using System.Globalization;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using PdfSharpCore.Pdf.Content;
using PdfSharpCore.Pdf.Content.Objects;
using PdfSharpCore.Pdf.IO;
using PdfSharpCore.Pdf.Security;
using PdfStudio.Core.Annotations;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Forms;

namespace PdfStudio.Editing.PdfSharp;


public sealed partial class PdfSharpEditorService : IPdfEditorService
{
    private static void DrawAnnotation(XGraphics gfx, PdfAnnotation ann)
    {
        var rect = NormalizeRect(ann.BoundsPt);
        double w = Math.Max(1.0, rect.Right - rect.Left);
        double h = Math.Max(1.0, rect.Bottom - rect.Top);

        switch (ann.Kind)
        {
            case AnnotationKind.Highlight:
            {
                var color = ParseColor(ann.ColorHex, XColor.FromArgb(102, 250, 204, 21), alphaOverride: 102);
                var brush = new XSolidBrush(color);
                if (ann.HighlightRectsPt.Count > 0)
                {
                    foreach (var hr in ann.HighlightRectsPt)
                    {
                        var r = NormalizeRect(hr);
                        gfx.DrawRectangle(brush, r.Left, r.Top, Math.Max(4.0, r.Right - r.Left), Math.Max(4.0, r.Bottom - r.Top));
                    }
                }
                else
                {
                    gfx.DrawRectangle(brush, rect.Left, rect.Top, w, h);
                }
                break;
            }
            case AnnotationKind.Underline:
            {
                var color = ParseColor(ann.ColorHex, XColor.FromArgb(255, 234, 179, 8));
                var pen = new XPen(color, Math.Max(1.0, ann.StrokeWidthPt));
                if (ann.HighlightRectsPt.Count > 0)
                {
                    foreach (var hr in ann.HighlightRectsPt)
                    {
                        var r = NormalizeRect(hr);
                        gfx.DrawLine(pen, r.Left, r.Bottom, r.Right, r.Bottom);
                    }
                }
                else
                {
                    gfx.DrawLine(pen, rect.Left, rect.Bottom, rect.Right, rect.Bottom);
                }
                break;
            }
            case AnnotationKind.Strikeout:
            {
                var color = ParseColor(ann.ColorHex, XColor.FromArgb(255, 239, 68, 68));
                var pen = new XPen(color, Math.Max(1.2, ann.StrokeWidthPt));
                if (ann.HighlightRectsPt.Count > 0)
                {
                    foreach (var hr in ann.HighlightRectsPt)
                    {
                        var r = NormalizeRect(hr);
                        double y = (r.Top + r.Bottom) * 0.5;
                        gfx.DrawLine(pen, r.Left, y, r.Right, y);
                    }
                }
                else
                {
                    double y = (rect.Top + rect.Bottom) * 0.5;
                    gfx.DrawLine(pen, rect.Left, y, rect.Right, y);
                }
                break;
            }
            case AnnotationKind.FreehandDraw:
            {
                if (ann.InkPointsPt.Count >= 2)
                {
                    var color = ParseColor(ann.ColorHex, XColor.FromArgb(255, 59, 130, 246));
                    var pen = new XPen(color, Math.Max(1.0, ann.StrokeWidthPt))
                    {
                        LineCap = XLineCap.Round,
                        LineJoin = XLineJoin.Round
                    };
                    var points = ann.InkPointsPt.Select(p => new XPoint(p.XPt, p.YPt)).ToArray();
                    gfx.DrawLines(pen, points);
                }
                break;
            }
            case AnnotationKind.TextBox:
            {
                string text = string.IsNullOrWhiteSpace(ann.TextContent) ? "Text" : ann.TextContent;
                var color = ParseColor(ann.ColorHex, XColor.FromArgb(255, 220, 38, 38));
                double fontSize = ann.FontSizePt > 0 ? ann.FontSizePt : 12.0;
                var font = ResolveSafeFont("Arial", fontSize, XFontStyle.Regular, gfx);
                gfx.DrawString(text, font, new XSolidBrush(color), new XPoint(rect.Left + 2, rect.Top + fontSize + 2));
                break;
            }
            case AnnotationKind.StickyNote:
            {
                var fill = XColor.FromArgb(245, 254, 240, 138);
                var border = XColor.FromArgb(255, 202, 138, 4);
                gfx.DrawRoundedRectangle(new XPen(border, 1), new XSolidBrush(fill), rect.Left, rect.Top, Math.Max(w, 110), Math.Max(h, 48), 4, 4);
                string noteText = string.IsNullOrWhiteSpace(ann.TextContent) ? "Note" : ann.TextContent;
                var font = ResolveSafeFont("Arial", 9.5, XFontStyle.Regular, gfx);
                gfx.DrawString(noteText, font, XBrushes.Black, new XRect(rect.Left + 6, rect.Top + 6, Math.Max(w, 110) - 12, Math.Max(h, 48) - 12), XStringFormats.TopLeft);
                break;
            }
            case AnnotationKind.SignatureStamp:
            {
                if (ann.SignaturePngBytes is { Length: > 0 } pngBytes)
                {
                    using var xImg = XImage.FromStream(() => new MemoryStream(pngBytes, writable: false));
                    gfx.DrawImage(xImg, rect.Left, rect.Top, w, h);
                }
                break;
            }
        }
    }


    private static void DrawTextEdit(XGraphics gfx, PdfTextEdit edit)
    {
        var rect = NormalizeRect(edit.OriginalBoundsPt);
        double fontSize = edit.FontSizePt > 1.0 ? edit.FontSizePt : 12.0;
        var style = (edit.IsBold, edit.IsItalic) switch
        {
            (true, true) => XFontStyle.BoldItalic,
            (true, false) => XFontStyle.Bold,
            (false, true) => XFontStyle.Italic,
            _ => XFontStyle.Regular
        };
        var font = ResolveSafeFont(edit.FontFamily, fontSize, style, gfx);
        var color = ParseColor(edit.ColorHex, XColor.FromArgb(255, 17, 24, 39));
        var brush = new XSolidBrush(color);

        double boxWidth = rect.Right - rect.Left;
        double maxWidth = boxWidth > 1.0 ? boxWidth : fontSize * 4.0;
        double lineHeight = fontSize * 1.25;
        var wrappedLines = WrapText(gfx, edit.NewText ?? string.Empty, font, maxWidth);

        for (int i = 0; i < wrappedLines.Count; i++)
        {
            double y = rect.Top + i * lineHeight;
            gfx.DrawString(
                wrappedLines[i],
                font,
                brush,
                new XRect(rect.Left, y, maxWidth, lineHeight * 1.2),
                XStringFormats.TopLeft);
        }
    }

    private static List<string> WrapText(XGraphics gfx, string rawText, XFont font, double maxWidth)
    {
        string normalized = rawText.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] paragraphs = normalized.Split('\n');
        var result = new List<string>(paragraphs.Length);

        foreach (string paragraph in paragraphs)
        {
            if (string.IsNullOrEmpty(paragraph))
            {
                result.Add(string.Empty);
                continue;
            }

            if (gfx.MeasureString(paragraph, font).Width <= maxWidth + 0.01)
            {
                result.Add(paragraph);
                continue;
            }

            string[] words = paragraph.Split(' ');
            var line = new System.Text.StringBuilder();
            foreach (string word in words)
            {
                string candidate = line.Length == 0 ? word : $"{line} {word}";
                if (line.Length == 0 || gfx.MeasureString(candidate, font).Width <= maxWidth + 0.01)
                {
                    line.Clear();
                    line.Append(candidate);
                }
                else
                {
                    result.Add(line.ToString());
                    line.Clear();
                    line.Append(word);
                }
            }

            if (line.Length > 0)
            {
                result.Add(line.ToString());
            }
        }

        return result;
    }

    private static XFont ResolveSafeFont(string? familyName, double fontSize, XFontStyle style, XGraphics gfx)
    {
        string requested = CleanFontFamilyName(familyName);
        var candidates = new List<(string Family, XFontStyle Style)>();
        var seen = new HashSet<(string, XFontStyle)>();

        void AddCandidate(string? fam, XFontStyle st)
        {
            if (string.IsNullOrWhiteSpace(fam)) return;
            var key = (fam.Trim(), st);
            if (seen.Add(key)) candidates.Add(key);
        }

        void AddFamilyWithStyleFallback(string? fam)
        {
            if (string.IsNullOrWhiteSpace(fam)) return;
            AddCandidate(fam, style);
            if (style != XFontStyle.Regular)
            {
                AddCandidate(fam, XFontStyle.Regular);
            }
        }

        AddFamilyWithStyleFallback(requested);

        string alias = requested.ToLowerInvariant() switch
        {
            "arialmt" or "helvetica" or "helveticaneue" or "helvetica neue" or "nimbus sans" or "liberation sans" or "dejavu sans" => "Arial",
            "times" or "times roman" or "times-roman" or "timesnewroman" or "liberation serif" or "dejavu serif" => "Times New Roman",
            "courier" or "couriernew" or "liberation mono" or "dejavu sans mono" => "Courier New",
            "segoeui" => "Segoe UI",
            _ => string.Empty
        };
        if (!string.IsNullOrEmpty(alias))
        {
            AddFamilyWithStyleFallback(alias);
        }

        AddFamilyWithStyleFallback(PdfSharpCore.Fonts.GlobalFontSettings.FontResolver?.DefaultFontName);
        AddFamilyWithStyleFallback("Arial");
        AddFamilyWithStyleFallback("Helvetica");
        AddFamilyWithStyleFallback("Segoe UI");
        AddFamilyWithStyleFallback("Liberation Sans");
        AddFamilyWithStyleFallback("DejaVu Sans");
        AddFamilyWithStyleFallback("Times New Roman");
        AddFamilyWithStyleFallback("Courier New");

        Exception? lastEx = null;
        foreach (var (fam, st) in candidates)
        {
            try
            {
                var font = new XFont(fam, fontSize, st);
                _ = gfx.MeasureString("A", font);
                return font;
            }
            catch (Exception ex)
            {
                lastEx = ex;
            }
        }

        throw new InvalidOperationException(
            $"Unable to resolve a usable font for '{familyName ?? "Arial"}'.",
            lastEx);
    }

    private static string CleanFontFamilyName(string? rawFamily)
    {
        string s = (rawFamily ?? string.Empty).Trim();
        if (s.Length > 7 && s[6] == '+')
        {
            bool hasTag = true;
            for (int i = 0; i < 6; i++)
            {
                if (s[i] < 'A' || s[i] > 'Z')
                {
                    hasTag = false;
                    break;
                }
            }
            if (hasTag) s = s[7..].Trim();
        }

        foreach (string suffix in (string[])[
            ",BoldItalic", ",Bold", ",Italic",
            "-BoldItalicMT", "-BoldMT", "-ItalicMT", "PS-BoldItalicMT", "PS-BoldMT", "PS-ItalicMT",
            "PSMT", "-BoldItalic", "-BoldOblique", "-Bold", "-Italic", "-Oblique", "-Regular", "MT"])
        {
            if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && s.Length > suffix.Length)
            {
                s = s[..^suffix.Length].Trim();
                break;
            }
        }

        if (s.EndsWith("PS", StringComparison.Ordinal) &&
            s.Contains("Times", StringComparison.OrdinalIgnoreCase) &&
            s.Length > 2)
        {
            s = s[..^2].Trim();
        }

        return string.IsNullOrWhiteSpace(s) ? "Arial" : s;
    }

    /// <summary>
    /// Strips underlying PDF text operators/glyph strings (and when <paramref name="stripNonTextContent"/> is true,
    /// overlapping Form XObjects, images, and vector paths) that intersect any target box.
    /// Propagates parse errors instead of leaving redacted content intact.
    /// </summary>
}
