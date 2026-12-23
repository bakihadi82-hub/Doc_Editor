using System.Globalization;
using System.Text;

namespace PdfStudio.Core.Documents.Flow;

/// <summary>
/// Compact RTF 1.9 serializer and parser for clipboard interoperability with Word and LibreOffice.
/// </summary>
internal static class FlowRtfCodec
{
    public static string Serialize(IReadOnlyList<FlowBlock> blocks, FlowStyleSheet styles)
    {
        var fonts = new List<string> { "Calibri" };
        var colors = new List<string> { "#1F1F1F" };

        int GetFontIndex(string? name)
        {
            string n = string.IsNullOrWhiteSpace(name) ? "Calibri" : name;
            int idx = fonts.FindIndex(f => string.Equals(f, n, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) return idx;
            fonts.Add(n);
            return fonts.Count - 1;
        }

        int GetColorIndex(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return 0;
            string norm = NormalizeHex(hex);
            int idx = colors.FindIndex(c => string.Equals(c, norm, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) return idx + 1;
            colors.Add(norm);
            return colors.Count;
        }

        var body = new StringBuilder();
        for (int bi = 0; bi < blocks.Count; bi++)
        {
            if (bi > 0) body.Append("\\par\r\n");
            if (blocks[bi] is FlowParagraphBlock p)
            {
                var st = styles.Resolve(p.StyleId);
                body.Append("\\pard");
                body.Append(p.Alignment switch
                {
                    FlowTextAlignment.Center => "\\qc",
                    FlowTextAlignment.Right => "\\qr",
                    FlowTextAlignment.Justify => "\\qj",
                    _ => "\\ql"
                });
                foreach (var run in p.Runs)
                {
                    int fi = GetFontIndex(run.FontFamily ?? st.FontFamily);
                    int fs = (int)Math.Round((run.FontSizePt ?? st.FontSizePt) * 2);
                    int ci = GetColorIndex(run.ForegroundHex ?? st.ForegroundHex);
                    body.Append('{');
                    body.Append($"\\f{fi}\\fs{fs}\\cf{ci}");
                    if (run.IsBold || st.IsBold) body.Append("\\b");
                    if (run.IsItalic || st.IsItalic) body.Append("\\i");
                    if (run.IsUnderline) body.Append("\\ul");
                    if (run.IsStrikethrough) body.Append("\\strike");
                    if (run.IsSuperscript) body.Append("\\super");
                    if (run.IsSubscript) body.Append("\\sub");
                    body.Append(' ');
                    EscapeRtfText(body, run.Text);
                    body.Append('}');
                }
            }
            else if (blocks[bi] is FlowTableBlock t)
            {
                EscapeRtfText(body, t.GetPlainText());
            }
        }

        var sb = new StringBuilder();
        sb.Append("{\\rtf1\\ansi\\deff0");
        sb.Append("{\\fonttbl");
        for (int i = 0; i < fonts.Count; i++) sb.Append($"{{\\f{i} {fonts[i]};}}");
        sb.Append('}');
        sb.Append("{\\colortbl;");
        foreach (string hex in colors)
        {
            byte r = Convert.ToByte(hex.Substring(1, 2), 16);
            byte g = Convert.ToByte(hex.Substring(3, 2), 16);
            byte b = Convert.ToByte(hex.Substring(5, 2), 16);
            sb.Append($"\\red{r}\\green{g}\\blue{b};");
        }
        sb.Append('}');
        sb.Append(body);
        sb.Append('}');
        return sb.ToString();
    }

    public static bool TryParse(string? rtf, out List<FlowBlock> blocks)
    {
        blocks = [];
        if (string.IsNullOrWhiteSpace(rtf) || !rtf.TrimStart().StartsWith("{\\rtf", StringComparison.OrdinalIgnoreCase))
            return false;

        var fontMap = ParseFontTable(rtf);
        var colorMap = ParseColorTable(rtf);
        var stack = new Stack<RtfState>();
        var state = new RtfState();
        var currentPara = new FlowParagraphBlock();
        var currentText = new StringBuilder();

        void FlushText()
        {
            if (currentText.Length == 0 || state.SkipGroup) { currentText.Clear(); return; }
            var run = new FlowRun
            {
                Text = currentText.ToString(),
                FontFamily = state.FontIndex is int fi && fontMap.TryGetValue(fi, out var fn) ? fn : null,
                FontSizePt = state.FontSizeHalfPt is int fs ? fs * 0.5 : null,
                IsBold = state.Bold,
                IsItalic = state.Italic,
                IsUnderline = state.Underline,
                IsStrikethrough = state.Strike,
                ForegroundHex = state.ColorIndex is int ci && colorMap.TryGetValue(ci, out var col) ? col : null
            };
            currentPara.Runs.Add(run);
            currentText.Clear();
        }

        int i = 0;
        while (i < rtf.Length)
        {
            char ch = rtf[i++];
            if (ch == '{')
            {
                FlushText();
                stack.Push(state);
                if (i + 1 < rtf.Length && rtf[i] == '\\')
                {
                    if (MatchesPrefix(rtf, i, "\\fonttbl") || MatchesPrefix(rtf, i, "\\colortbl") ||
                        MatchesPrefix(rtf, i, "\\stylesheet") || MatchesPrefix(rtf, i, "\\info") ||
                        MatchesPrefix(rtf, i, "\\*"))
                    {
                        state.SkipGroup = true;
                    }
                }
            }
            else if (ch == '}')
            {
                FlushText();
                if (stack.Count > 0) state = stack.Pop();
            }
            else if (ch == '\\')
            {
                if (i >= rtf.Length) break;
                char next = rtf[i];
                if (next is '\\' or '{' or '}')
                {
                    currentText.Append(next);
                    i++;
                    continue;
                }
                if (next == '\'')
                {
                    if (i + 2 < rtf.Length && byte.TryParse(rtf.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte bVal))
                    {
                        currentText.Append((char)bVal);
                        i += 3;
                    }
                    continue;
                }

                var wordSb = new StringBuilder();
                while (i < rtf.Length && char.IsLetter(rtf[i])) wordSb.Append(rtf[i++]);
                var numSb = new StringBuilder();
                if (i < rtf.Length && rtf[i] == '-') numSb.Append(rtf[i++]);
                while (i < rtf.Length && char.IsDigit(rtf[i])) numSb.Append(rtf[i++]);
                if (i < rtf.Length && rtf[i] == ' ') i++;

                string ctrl = wordSb.ToString();
                int? param = int.TryParse(numSb.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int pv) ? pv : null;
                if (state.SkipGroup) continue;

                FlushText();
                switch (ctrl)
                {
                    case "par":
                        currentPara.MergeAdjacentRuns();
                        blocks.Add(currentPara);
                        currentPara = new FlowParagraphBlock { Alignment = state.Alignment };
                        break;
                    case "line": currentText.Append('\n'); break;
                    case "tab": currentText.Append('\t'); break;
                    case "b": state.Bold = param != 0; break;
                    case "i": state.Italic = param != 0; break;
                    case "ul": state.Underline = param != 0; break;
                    case "ulnone": state.Underline = false; break;
                    case "strike": state.Strike = param != 0; break;
                    case "f": if (param.HasValue) state.FontIndex = param; break;
                    case "fs": if (param is > 0) state.FontSizeHalfPt = param; break;
                    case "cf": if (param.HasValue) state.ColorIndex = param == 0 ? null : param; break;
                    case "ql": state.Alignment = currentPara.Alignment = FlowTextAlignment.Left; break;
                    case "qc": state.Alignment = currentPara.Alignment = FlowTextAlignment.Center; break;
                    case "qr": state.Alignment = currentPara.Alignment = FlowTextAlignment.Right; break;
                    case "qj": state.Alignment = currentPara.Alignment = FlowTextAlignment.Justify; break;
                    case "u":
                        if (param.HasValue)
                        {
                            int code = param.Value < 0 ? param.Value + 65536 : param.Value;
                            currentText.Append((char)code);
                            if (i < rtf.Length && rtf[i] == '?') i++;
                        }
                        break;
                }
            }
            else if (ch is not '\r' and not '\n' && !state.SkipGroup)
            {
                currentText.Append(ch);
            }
        }

        FlushText();
        if (currentPara.Runs.Count > 0 || blocks.Count == 0)
        {
            currentPara.MergeAdjacentRuns();
            blocks.Add(currentPara);
        }
        return blocks.Count > 0;
    }

    private static Dictionary<int, string> ParseFontTable(string rtf)
    {
        var map = new Dictionary<int, string>();
        int start = rtf.IndexOf("{\\fonttbl", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return map;
        int depth = 0;
        int end = start;
        for (; end < rtf.Length; end++)
        {
            if (rtf[end] == '{') depth++;
            else if (rtf[end] == '}' && --depth == 0) break;
        }
        string slice = rtf[start..Math.Min(rtf.Length, end + 1)];
        var matches = System.Text.RegularExpressions.Regex.Matches(slice, @"\\f(\d+)[^;{}]*?\s+([^;{}]+);");
        foreach (System.Text.RegularExpressions.Match m in matches)
        {
            if (int.TryParse(m.Groups[1].Value, out int id))
                map[id] = m.Groups[2].Value.Trim();
        }
        return map;
    }

    private static Dictionary<int, string> ParseColorTable(string rtf)
    {
        var map = new Dictionary<int, string>();
        int start = rtf.IndexOf("{\\colortbl", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return map;
        int end = rtf.IndexOf('}', start);
        if (end <= start) return map;
        string slice = rtf[(start + 10)..end];
        string[] entries = slice.Split(';');
        for (int idx = 0; idx < entries.Length; idx++)
        {
            var e = entries[idx];
            var rm = System.Text.RegularExpressions.Regex.Match(e, @"\\red(\d+)");
            var gm = System.Text.RegularExpressions.Regex.Match(e, @"\\green(\d+)");
            var bm = System.Text.RegularExpressions.Regex.Match(e, @"\\blue(\d+)");
            if (rm.Success && gm.Success && bm.Success)
            {
                map[idx] = $"#{int.Parse(rm.Groups[1].Value):X2}{int.Parse(gm.Groups[1].Value):X2}{int.Parse(bm.Groups[1].Value):X2}";
            }
        }
        return map;
    }

    private static void EscapeRtfText(StringBuilder sb, string text)
    {
        foreach (char c in text)
        {
            if (c == '\\') sb.Append(@"\\");
            else if (c == '{') sb.Append(@"\{");
            else if (c == '}') sb.Append(@"\}");
            else if (c == '\n') sb.Append("\\line ");
            else if (c == '\t') sb.Append("\\tab ");
            else if (c > 127) sb.Append($"\\u{(short)c}?");
            else sb.Append(c);
        }
    }

    private static bool MatchesPrefix(string s, int idx, string prefix) =>
        idx + prefix.Length <= s.Length && string.Compare(s, idx, prefix, 0, prefix.Length, StringComparison.OrdinalIgnoreCase) == 0;

    private static string NormalizeHex(string hex)
    {
        string h = hex.Trim().TrimStart('#');
        return h.Length == 6 ? "#" + h.ToUpperInvariant() : "#1F1F1F";
    }

    private struct RtfState
    {
        public bool Bold, Italic, Underline, Strike, SkipGroup;
        public int? FontIndex, FontSizeHalfPt, ColorIndex;
        public FlowTextAlignment Alignment;
    }
}
