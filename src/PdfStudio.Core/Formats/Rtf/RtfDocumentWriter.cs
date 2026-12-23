using System.Globalization;
using System.Text;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.Core.Formats.Rtf;

internal static class RtfDocumentWriter
{
    public static Task SaveAtomicAsync(string targetFilePath, FlowDocument document, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            string dir = Path.GetDirectoryName(targetFilePath) ?? ".";
            Directory.CreateDirectory(dir);
            string tempPath = Path.Combine(dir, $".{Path.GetFileName(targetFilePath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                string rtf = Serialize(document);
                File.WriteAllText(tempPath, rtf, Encoding.ASCII);

                var info = new FileInfo(tempPath);
                if (!info.Exists || info.Length == 0)
                    throw new IOException("Atomic RTF save verification failed.");

                File.Move(tempPath, targetFilePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
                }
            }
        }, ct);
    }

    public static string Serialize(FlowDocument doc)
    {
        var fonts = new List<string> { "Calibri" };
        var fontMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Calibri"] = 0 };
        var colors = new List<string>();
        var colorMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        int RegisterFont(string? fam)
        {
            string clean = string.IsNullOrWhiteSpace(fam) ? "Calibri" : fam.Trim();
            if (!fontMap.TryGetValue(clean, out int idx))
            {
                idx = fonts.Count;
                fonts.Add(clean);
                fontMap[clean] = idx;
            }
            return idx;
        }

        int RegisterColor(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return 0;
            string clean = hex.Trim().TrimStart('#');
            if (clean.Length == 8) clean = clean[2..];
            if (clean.Length != 6) return 0;
            if (!colorMap.TryGetValue(clean, out int idx))
            {
                colors.Add(clean);
                idx = colors.Count; // 1-based (index 0 is auto ;)
                colorMap[clean] = idx;
            }
            return idx;
        }

        // Pre-scan fonts & colors.
        foreach (var b in doc.Blocks)
        {
            if (b is FlowParagraphBlock p)
            {
                var ps = doc.StyleSheet.Resolve(p.StyleId);
                RegisterFont(ps.FontFamily);
                RegisterColor(ps.ForegroundHex);
                foreach (var r in p.Runs)
                {
                    RegisterFont(r.FontFamily);
                    RegisterColor(r.ForegroundHex);
                    RegisterColor(r.HighlightHex);
                }
            }
            else if (b is FlowTableBlock tbl)
            {
                foreach (var cell in tbl.Rows.SelectMany(r => r.Cells))
                foreach (var p2 in cell.Paragraphs)
                foreach (var r in p2.Runs)
                {
                    RegisterFont(r.FontFamily);
                    RegisterColor(r.ForegroundHex);
                    RegisterColor(r.HighlightHex);
                }
            }
        }

        var sb = new StringBuilder();
        sb.Append("{\\rtf1\\ansi\\ansicpg1252\\deff0\\uc1");
        sb.Append("{\\fonttbl");
        for (int i = 0; i < fonts.Count; i++)
            sb.Append($"{{\\f{i}\\fswiss {fonts[i]};}}");
        sb.Append('}');

        sb.Append("{\\colortbl ;");
        foreach (string hex in colors)
        {
            int r = int.Parse(hex[..2], NumberStyles.HexNumber);
            int g = int.Parse(hex.Substring(2, 2), NumberStyles.HexNumber);
            int b = int.Parse(hex.Substring(4, 2), NumberStyles.HexNumber);
            sb.Append($"\\red{r}\\green{g}\\blue{b};");
        }
        sb.Append('}');

        var pg = doc.PageSettings;
        sb.Append($"\\paperw{(int)Math.Round(pg.PageWidthPt * 20)}");
        sb.Append($"\\paperh{(int)Math.Round(pg.PageHeightPt * 20)}");
        sb.Append($"\\margl{(int)Math.Round(pg.MarginLeftPt * 20)}");
        sb.Append($"\\margr{(int)Math.Round(pg.MarginRightPt * 20)}");
        sb.Append($"\\margt{(int)Math.Round(pg.MarginTopPt * 20)}");
        sb.Append($"\\margb{(int)Math.Round(pg.MarginBottomPt * 20)}\n");

        var listCounters = new int[6];
        foreach (var block in doc.Blocks)
        {
            if (block is FlowPageBreakBlock)
            {
                sb.Append("\\page\n");
                continue;
            }
            if (block is FlowHorizontalRuleBlock)
            {
                sb.Append("\\pard\\brdrb\\brdrs\\brdrw10 \\par\n");
                continue;
            }
            if (block is FlowParagraphBlock p)
            {
                WriteParagraph(sb, p, doc.StyleSheet, listCounters, RegisterFont, RegisterColor, inTable: false);
                sb.Append("\\par\n");
            }
            else if (block is FlowTableBlock tbl)
            {
                Array.Clear(listCounters);
                int cols = Math.Max(1, tbl.ColumnCount);
                int totalTwips = (int)Math.Round(doc.PageSettings.ContentWidthPt * 20);
                int colTwips = Math.Max(720, totalTwips / cols);
                foreach (var row in tbl.Rows)
                {
                    sb.Append("\\trowd\\trgaph108");
                    for (int c = 0; c < row.Cells.Count; c++)
                        sb.Append($"\\cellx{colTwips * (c + 1)}");
                    sb.Append('\n');
                    foreach (var cell in row.Cells)
                    {
                        for (int pi = 0; pi < cell.Paragraphs.Count; pi++)
                        {
                            if (pi > 0) sb.Append("\\line ");
                            WriteParagraph(sb, cell.Paragraphs[pi], doc.StyleSheet, listCounters, RegisterFont, RegisterColor, inTable: true);
                        }
                        sb.Append("\\cell ");
                    }
                    sb.Append("\\row\n");
                }
            }
        }

        sb.Append('}');
        return sb.ToString();
    }

    private static void WriteParagraph(
        StringBuilder sb,
        FlowParagraphBlock p,
        FlowStyleSheet sheet,
        int[] listCounters,
        Func<string?, int> regFont,
        Func<string?, int> regColor,
        bool inTable)
    {
        var pStyle = sheet.Resolve(p.StyleId);
        sb.Append(inTable ? "\\pard\\intbl" : "\\pard");
        sb.Append(p.Alignment switch
        {
            FlowTextAlignment.Center => "\\qc",
            FlowTextAlignment.Right => "\\qr",
            FlowTextAlignment.Justify => "\\qj",
            _ => "\\ql"
        });
        if (pStyle.OutlineLevel is int ol) sb.Append($"\\outlinelevel{ol}");
        if (p.SpaceBeforePt > 0) sb.Append($"\\sb{(int)Math.Round(p.SpaceBeforePt * 20)}");
        if (p.SpaceAfterPt > 0) sb.Append($"\\sa{(int)Math.Round(p.SpaceAfterPt * 20)}");
        if (p.LeftIndentPt > 0) sb.Append($"\\li{(int)Math.Round(p.LeftIndentPt * 20)}");

        if (!inTable && p.ListKind == FlowListKind.Bullet)
        {
            Array.Clear(listCounters);
            sb.Append("\\u8226? ");
        }
        else if (!inTable && p.ListKind == FlowListKind.Numbered)
        {
            int lvl = Math.Clamp(p.ListLevel, 0, 5);
            listCounters[lvl]++;
            for (int j = lvl + 1; j < 6; j++) listCounters[j] = 0;
            sb.Append($"{listCounters[lvl]}. ");
        }
        else if (!inTable)
        {
            Array.Clear(listCounters);
        }

        foreach (var run in p.Runs)
        {
            if (string.IsNullOrEmpty(run.Text)) continue;
            int fIdx = regFont(run.FontFamily ?? pStyle.FontFamily);
            double sizePt = run.FontSizePt ?? pStyle.FontSizePt;
            bool bold = run.IsBold || pStyle.IsBold;
            bool italic = run.IsItalic || pStyle.IsItalic;
            int fg = regColor(run.ForegroundHex ?? pStyle.ForegroundHex);
            int hl = regColor(run.HighlightHex);

            sb.Append('{');
            sb.Append($"\\f{fIdx}\\fs{(int)Math.Round(sizePt * 2)}");
            if (bold) sb.Append("\\b");
            if (italic) sb.Append("\\i");
            if (run.UnderlineStyle != FlowUnderlineStyle.None) sb.Append("\\ul");
            if (run.IsStrikethrough) sb.Append("\\strike");
            if (run.IsSuperscript) sb.Append("\\super");
            else if (run.IsSubscript) sb.Append("\\sub");
            if (fg > 0) sb.Append($"\\cf{fg}");
            if (hl > 0) sb.Append($"\\highlight{hl}");
            sb.Append(' ');
            EscapeText(sb, run.Text);
            sb.Append('}');
        }
    }

    private static void EscapeText(StringBuilder sb, string text)
    {
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '{': sb.Append("\\{"); break;
                case '}': sb.Append("\\}"); break;
                case '\n': sb.Append("\\line "); break;
                case '\r': break;
                case '\t': sb.Append("\\tab "); break;
                default:
                    if (c <= 127) sb.Append(c);
                    else
                    {
                        short signed = unchecked((short)c);
                        sb.Append($"\\u{signed}?");
                    }
                    break;
            }
        }
    }
}
