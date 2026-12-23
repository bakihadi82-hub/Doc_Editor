using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfStudio.Core.Documents.Flow;

/// <summary>
/// Rich clipboard codec for Windows CF_HTML, RTF 1.9 (delegating to <see cref="FlowRtfCodec"/>),
/// and plain UTF-8 text so copy/paste preserves formatting with Word, browsers, and LibreOffice.
/// </summary>
public static partial class FlowClipboardCodec
{
    public static string SerializePlainText(IReadOnlyList<FlowBlock> blocks) =>
        string.Join(Environment.NewLine, blocks.Select(b => b.GetPlainText()));

    public static string SerializeHtmlFragment(IReadOnlyList<FlowBlock> blocks, FlowStyleSheet styles)
    {
        var body = new StringBuilder();
        foreach (var block in blocks)
        {
            switch (block)
            {
                case FlowParagraphBlock p:
                    AppendParagraphHtml(body, p, styles);
                    break;
                case FlowTableBlock t:
                    AppendTableHtml(body, t, styles);
                    break;
                case FlowHorizontalRuleBlock:
                    body.Append("<hr />");
                    break;
                case FlowPageBreakBlock:
                    body.Append("<div style=\"page-break-after:always\"></div>");
                    break;
            }
        }

        const string prefix = "Version:0.9\r\nStartHTML:0000000000\r\nEndHTML:0000000000\r\nStartFragment:0000000000\r\nEndFragment:0000000000\r\n<html><body><!--StartFragment-->";
        const string suffix = "<!--EndFragment--></body></html>";
        string html = prefix + body + suffix;

        int startHtml = Encoding.UTF8.GetByteCount("Version:0.9\r\nStartHTML:0000000000\r\nEndHTML:0000000000\r\nStartFragment:0000000000\r\nEndFragment:0000000000\r\n");
        int startFrag = Encoding.UTF8.GetByteCount(prefix);
        int endFrag = startFrag + Encoding.UTF8.GetByteCount(body.ToString());
        int endHtml = Encoding.UTF8.GetByteCount(html);

        return $"Version:0.9\r\nStartHTML:{startHtml:D10}\r\nEndHTML:{endHtml:D10}\r\nStartFragment:{startFrag:D10}\r\nEndFragment:{endFrag:D10}\r\n<html><body><!--StartFragment-->{body}<!--EndFragment--></body></html>";
    }

    private static void AppendParagraphHtml(StringBuilder sb, FlowParagraphBlock p, FlowStyleSheet styles)
    {
        string tag = p.ListKind != FlowListKind.None ? "li" : p.StyleId switch
        {
            FlowStyleIds.Heading1 or FlowStyleIds.Title => "h1",
            FlowStyleIds.Heading2 or FlowStyleIds.Subtitle => "h2",
            FlowStyleIds.Heading3 => "h3",
            FlowStyleIds.Heading4 => "h4",
            FlowStyleIds.Heading5 => "h5",
            FlowStyleIds.Heading6 => "h6",
            FlowStyleIds.Quote => "blockquote",
            _ => "p"
        };

        var pStyles = new List<string>();
        if (p.Alignment != FlowTextAlignment.Left)
            pStyles.Add($"text-align:{p.Alignment.ToString().ToLowerInvariant()}");
        if (p.LeftIndentPt > 0.5)
            pStyles.Add($"margin-left:{p.LeftIndentPt:0.#}pt");

        sb.Append('<').Append(tag);
        if (pStyles.Count > 0) sb.Append(" style=\"").Append(string.Join(";", pStyles)).Append('"');
        if (p.ListKind == FlowListKind.Numbered) sb.Append(" data-list=\"ol\"");
        sb.Append('>');

        var resolved = styles.Resolve(p.StyleId);
        foreach (var run in p.Runs)
        {
            AppendRunHtml(sb, run, resolved);
        }
        sb.Append("</").Append(tag).Append('>');
    }

    private static void AppendRunHtml(StringBuilder sb, FlowRun run, FlowParagraphStyle style)
    {
        var css = new List<string>();
        if (!string.IsNullOrWhiteSpace(run.FontFamily)) css.Add($"font-family:'{WebUtility.HtmlEncode(run.FontFamily)}'");
        if (run.FontSizePt is double sz) css.Add($"font-size:{sz:0.#}pt");
        if (!string.IsNullOrWhiteSpace(run.ForegroundHex))
            css.Add($"color:{run.ForegroundHex}");
        if (!string.IsNullOrWhiteSpace(run.HighlightHex))
            css.Add($"background-color:{run.HighlightHex}");

        string content = WebUtility.HtmlEncode(run.Text).Replace("\n", "<br />");
        if (run.IsBold) content = $"<strong>{content}</strong>";
        if (run.IsItalic) content = $"<em>{content}</em>";
        if (run.IsUnderline) content = $"<u>{content}</u>";
        if (run.IsStrikethrough) content = $"<s>{content}</s>";
        if (run.IsSuperscript) content = $"<sup>{content}</sup>";
        if (run.IsSubscript) content = $"<sub>{content}</sub>";
        if (css.Count > 0) content = $"<span style=\"{string.Join(";", css)}\">{content}</span>";
        if (!string.IsNullOrWhiteSpace(run.HyperlinkUri))
            content = $"<a href=\"{WebUtility.HtmlEncode(run.HyperlinkUri)}\">{content}</a>";

        sb.Append(content);
    }

    private static void AppendTableHtml(StringBuilder sb, FlowTableBlock table, FlowStyleSheet styles)
    {
        sb.Append("<table style=\"border-collapse:collapse\">");
        foreach (var row in table.Rows)
        {
            sb.Append("<tr>");
            foreach (var cell in row.Cells)
            {
                string bg = !string.IsNullOrWhiteSpace(cell.ShadingHex) ? $";background-color:{cell.ShadingHex}" : string.Empty;
                sb.Append($"<td style=\"border:1px solid {table.BorderColorHex ?? "#C6C6C6"};padding:4px{bg}\">");
                foreach (var p in cell.Paragraphs)
                {
                    AppendParagraphHtml(sb, p, styles);
                }
                sb.Append("</td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</table>");
    }

    public static bool TryParseHtml(string? html, out List<FlowBlock> blocks)
    {
        blocks = [];
        if (string.IsNullOrWhiteSpace(html)) return false;

        int sf = html.IndexOf("<!--StartFragment-->", StringComparison.OrdinalIgnoreCase);
        int ef = html.IndexOf("<!--EndFragment-->", StringComparison.OrdinalIgnoreCase);
        string fragment = sf >= 0 && ef > sf ? html[(sf + 20)..ef] : html;
        if (!fragment.Contains('<')) return false;

        // Parse simple block-level tags cleanly using a lightweight state machine.
        var tableMatches = TableBlockRegex().Matches(fragment);
        int cursor = 0;
        foreach (Match tm in tableMatches)
        {
            if (tm.Index > cursor) ParseNonTableHtml(fragment[cursor..tm.Index], blocks);
            var tbl = ParseTableHtml(tm.Value);
            if (tbl is not null) blocks.Add(tbl);
            cursor = tm.Index + tm.Length;
        }
        if (cursor < fragment.Length) ParseNonTableHtml(fragment[cursor..], blocks);

        return blocks.Count > 0;
    }

    private static FlowTableBlock? ParseTableHtml(string tableHtml)
    {
        var table = new FlowTableBlock();
        foreach (Match rm in TableRowRegex().Matches(tableHtml))
        {
            var row = new FlowTableRow();
            foreach (Match cm in TableCellRegex().Matches(rm.Groups[1].Value))
            {
                string cellInner = cm.Groups[2].Value;
                var cellBlocks = new List<FlowBlock>();
                ParseNonTableHtml(cellInner, cellBlocks);
                var paras = cellBlocks.OfType<FlowParagraphBlock>().ToList();
                if (paras.Count == 0) paras.Add(new FlowParagraphBlock());
                row.Cells.Add(new FlowTableCell { Paragraphs = paras });
            }
            if (row.Cells.Count > 0) table.Rows.Add(row);
        }
        return table.Rows.Count > 0 ? table : null;
    }

    private static void ParseNonTableHtml(string html, List<FlowBlock> blocks)
    {
        var blockMatches = BlockTagRegex().Matches(html);
        if (blockMatches.Count == 0)
        {
            var runs = ParseInlineHtml(html);
            if (runs.Count > 0) blocks.Add(new FlowParagraphBlock { Runs = runs });
            return;
        }

        foreach (Match bm in blockMatches)
        {
            string tag = bm.Groups[1].Value.ToLowerInvariant();
            string attrs = bm.Groups[2].Value;
            string inner = bm.Groups[3].Value;

            if (tag == "hr")
            {
                blocks.Add(new FlowHorizontalRuleBlock());
                continue;
            }

            var p = new FlowParagraphBlock
            {
                StyleId = tag switch
                {
                    "h1" => FlowStyleIds.Heading1,
                    "h2" => FlowStyleIds.Heading2,
                    "h3" => FlowStyleIds.Heading3,
                    "h4" => FlowStyleIds.Heading4,
                    "h5" => FlowStyleIds.Heading5,
                    "h6" => FlowStyleIds.Heading6,
                    "blockquote" => FlowStyleIds.Quote,
                    _ => FlowStyleIds.Normal
                },
                ListKind = tag == "li"
                    ? (attrs.Contains("data-list=\"ol\"", StringComparison.OrdinalIgnoreCase) ? FlowListKind.Numbered : FlowListKind.Bullet)
                    : FlowListKind.None,
                Runs = ParseInlineHtml(inner)
            };

            if (attrs.Contains("text-align:center", StringComparison.OrdinalIgnoreCase)) p.Alignment = FlowTextAlignment.Center;
            else if (attrs.Contains("text-align:right", StringComparison.OrdinalIgnoreCase)) p.Alignment = FlowTextAlignment.Right;
            else if (attrs.Contains("text-align:justify", StringComparison.OrdinalIgnoreCase)) p.Alignment = FlowTextAlignment.Justify;

            if (p.Runs.Count == 0) p.Runs.Add(new FlowRun());
            blocks.Add(p);
        }
    }

    private static List<FlowRun> ParseInlineHtml(string html)
    {
        var runs = new List<FlowRun>();
        var stack = new Stack<FlowRun>();
        stack.Push(new FlowRun());

        foreach (Match m in HtmlTokenRegex().Matches(html))
        {
            if (m.Groups["tag"].Success)
            {
                string rawTag = m.Groups["tag"].Value;
                bool closing = rawTag.StartsWith('/');
                string tagName = m.Groups["name"].Value.ToLowerInvariant();
                string attrs = m.Groups["attrs"].Value;

                if (tagName == "br")
                {
                    AppendRunText(runs, stack.Peek(), "\n");
                    continue;
                }

                if (closing)
                {
                    if (stack.Count > 1 && IsInlineTag(tagName)) stack.Pop();
                    continue;
                }

                if (!IsInlineTag(tagName)) continue;
                var next = stack.Peek().CloneWithText(string.Empty);
                switch (tagName)
                {
                    case "b" or "strong": next.IsBold = true; break;
                    case "i" or "em": next.IsItalic = true; break;
                    case "u": next.IsUnderline = true; break;
                    case "s" or "del" or "strike": next.IsStrikethrough = true; break;
                    case "sup": next.IsSuperscript = true; break;
                    case "sub": next.IsSubscript = true; break;
                    case "a":
                        var href = HrefAttrRegex().Match(attrs);
                        if (href.Success) next.HyperlinkUri = WebUtility.HtmlDecode(href.Groups[1].Value);
                        next.IsUnderline = true;
                        break;
                    case "span":
                        ApplyCssStyleToRun(next, attrs);
                        break;
                }
                stack.Push(next);
            }
            else
            {
                string text = WebUtility.HtmlDecode(m.Value);
                if (text.Length > 0) AppendRunText(runs, stack.Peek(), text);
            }
        }

        return runs;
    }

    private static void ApplyCssStyleToRun(FlowRun run, string attrs)
    {
        var color = CssColorRegex().Match(attrs);
        if (color.Success) run.ForegroundHex = color.Groups[1].Value;
        var bg = CssBgColorRegex().Match(attrs);
        if (bg.Success) run.HighlightHex = bg.Groups[1].Value;
        var font = CssFontFamilyRegex().Match(attrs);
        if (font.Success) run.FontFamily = font.Groups[1].Value.Trim('\'', '"', ' ');
        var size = CssFontSizePtRegex().Match(attrs);
        if (size.Success && double.TryParse(size.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pt))
            run.FontSizePt = Math.Clamp(pt, 6, 96);
    }

    private static void AppendRunText(List<FlowRun> runs, FlowRun style, string text)
    {
        if (runs.Count > 0 && runs[^1].HasSameFormatting(style))
            runs[^1].Text += text;
        else
            runs.Add(style.CloneWithText(text));
    }

    private static bool IsInlineTag(string name) =>
        name is "b" or "strong" or "i" or "em" or "u" or "s" or "del" or "strike" or "sup" or "sub" or "a" or "span";

    public static string SerializeRtf(IReadOnlyList<FlowBlock> blocks, FlowStyleSheet styles) =>
        FlowRtfCodec.Serialize(blocks, styles);

    public static bool TryParseRtf(string? rtf, out List<FlowBlock> blocks) =>
        FlowRtfCodec.TryParse(rtf, out blocks);

    [GeneratedRegex(@"<table\b[^>]*>.*?</table>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex TableBlockRegex();

    [GeneratedRegex(@"<tr\b[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex TableRowRegex();

    [GeneratedRegex(@"<(td|th)\b[^>]*>(.*?)</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex TableCellRegex();

    [GeneratedRegex(@"<(p|h1|h2|h3|h4|h5|h6|li|blockquote|div|hr)\b([^>]*)>(?:(.*?)</\1>)?", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex BlockTagRegex();

    [GeneratedRegex(@"<(?<tag>/?(?<name>[a-zA-Z0-9]+)(?<attrs>[^>]*)?)>|[^<]+", RegexOptions.Singleline | RegexOptions.Compiled)]
    private static partial Regex HtmlTokenRegex();

    [GeneratedRegex(@"href\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HrefAttrRegex();

    [GeneratedRegex(@"(?<!background-)color\s*:\s*(#[0-9A-Fa-f]{6})", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssColorRegex();

    [GeneratedRegex(@"background-color\s*:\s*(#[0-9A-Fa-f]{6})", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssBgColorRegex();

    [GeneratedRegex(@"font-family\s*:\s*([^;""']+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssFontFamilyRegex();

    [GeneratedRegex(@"font-size\s*:\s*([0-9]+(?:\.[0-9]+)?)\s*pt", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssFontSizePtRegex();
}
