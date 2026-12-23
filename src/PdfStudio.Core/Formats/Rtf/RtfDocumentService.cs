using System.Text;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.Core.Formats.Rtf;

/// <summary>
/// Native RTF 1.9 reader converting rich text documents directly into <see cref="FlowDocument"/>.
/// </summary>
public static class RtfDocumentService
{
    static RtfDocumentService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private sealed class RtfState
    {
        public string? FontFamily { get; set; }
        public int FontIndex { get; set; }
        public double FontSizePt { get; set; } = 11.0;
        public bool IsBold { get; set; }
        public bool IsItalic { get; set; }
        public bool IsUnderline { get; set; }
        public bool IsStrike { get; set; }
        public bool IsSuper { get; set; }
        public bool IsSub { get; set; }
        public int ForeColorIndex { get; set; }
        public int HighlightColorIndex { get; set; }
        public int UnicodeSkipCount { get; set; } = 1;
        public bool InSkipDestination { get; set; }
        public string? ActiveDestination { get; set; }

        public RtfState Clone() => (RtfState)MemberwiseClone();
    }

    public static Task<FlowDocument> LoadAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            string rtf = File.ReadAllText(filePath, Encoding.Latin1);
            return Parse(rtf);
        }, ct);
    }

    public static Task SaveAtomicAsync(string targetFilePath, FlowDocument document, CancellationToken ct = default)
        => RtfDocumentWriter.SaveAtomicAsync(targetFilePath, document, ct);

    public static FlowDocument Parse(string rtf)
    {
        var doc = new FlowDocument();
        if (string.IsNullOrWhiteSpace(rtf))
        {
            doc.Blocks.Add(new FlowParagraphBlock());
            return doc;
        }

        var win1252 = Encoding.GetEncoding(1252);
        var fonts = new Dictionary<int, string>();
        var colors = new List<string?> { null };
        var stack = new Stack<RtfState>();
        var state = new RtfState();

        var curPara = new FlowParagraphBlock();
        int curOutlineLevel = -1;
        bool inTableRow = false;
        var tableRows = new List<List<string>>();
        var currentRowCells = new List<string>();
        var cellBuffer = new StringBuilder();
        var pendingTable = new List<FlowTableRow>();

        var fontTblBuf = new StringBuilder();
        int parsingFontIdx = -1;
        var colorBuf = new StringBuilder();
        int cR = 0, cG = 0, cB = 0;
        bool colorHasValue = false;
        int skipChars = 0;

        void FlushParagraph(bool isTableCell = false)
        {
            if (isTableCell)
            {
                cellBuffer.Append(curPara.PlainText);
                curPara = new FlowParagraphBlock();
                curOutlineLevel = -1;
                return;
            }
            if (pendingTable.Count > 0 && !inTableRow)
            {
                doc.Blocks.Add(new FlowTableBlock { Rows = [.. pendingTable] });
                pendingTable.Clear();
            }
            ApplyHeadingHeuristic(curPara, curOutlineLevel);
            curPara.MergeAdjacentRuns();
            doc.Blocks.Add(curPara);
            curPara = new FlowParagraphBlock { Alignment = curPara.Alignment };
            curOutlineLevel = -1;
        }

        void EmitText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (state.ActiveDestination == "fonttbl") { fontTblBuf.Append(text); return; }
            if (state.ActiveDestination == "colortbl")
            {
                foreach (char ch in text)
                {
                    if (ch == ';')
                    {
                        colors.Add(colorHasValue ? $"#{cR:X2}{cG:X2}{cB:X2}" : null);
                        cR = cG = cB = 0;
                        colorHasValue = false;
                    }
                }
                return;
            }
            if (state.InSkipDestination) return;

            if (text.Contains("•") && curPara.PlainText.Length == 0 && curPara.ListKind == FlowListKind.None)
            {
                curPara.ListKind = FlowListKind.Bullet;
                text = text.TrimStart('•', ' ', '\t');
                if (text.Length == 0) return;
            }

            string? font = state.FontFamily ?? (fonts.TryGetValue(state.FontIndex, out var fn) ? fn : null);
            string? fg = state.ForeColorIndex > 0 && state.ForeColorIndex < colors.Count ? colors[state.ForeColorIndex] : null;
            string? hl = state.HighlightColorIndex > 0 && state.HighlightColorIndex < colors.Count ? colors[state.HighlightColorIndex] : null;

            curPara.Runs.Add(new FlowRun
            {
                Text = text,
                FontFamily = font,
                FontSizePt = state.FontSizePt,
                IsBold = state.IsBold,
                IsItalic = state.IsItalic,
                UnderlineStyle = state.IsUnderline ? FlowUnderlineStyle.Single : FlowUnderlineStyle.None,
                IsStrikethrough = state.IsStrike,
                IsSuperscript = state.IsSuper,
                IsSubscript = state.IsSub,
                ForegroundHex = fg,
                HighlightHex = hl
            });
        }

        int i = 0;
        while (i < rtf.Length)
        {
            char ch = rtf[i];
            if (ch == '\r' || ch == '\n') { i++; continue; }

            if (skipChars > 0 && ch != '\\' && ch != '{' && ch != '}')
            {
                skipChars--;
                i++;
                continue;
            }

            if (ch == '{')
            {
                stack.Push(state.Clone());
                if (state.ActiveDestination == "fonttbl") fontTblBuf.Clear();
                i++;
                continue;
            }

            if (ch == '}')
            {
                if (state.ActiveDestination == "fonttbl" && parsingFontIdx >= 0)
                {
                    string fName = fontTblBuf.ToString().Trim(';', ' ');
                    if (!string.IsNullOrEmpty(fName)) fonts[parsingFontIdx] = fName;
                    parsingFontIdx = -1;
                    fontTblBuf.Clear();
                }
                if (stack.Count > 0) state = stack.Pop();
                i++;
                continue;
            }

            if (ch == '\\')
            {
                i++;
                if (i >= rtf.Length) break;
                char next = rtf[i];

                if (next == '\\' || next == '{' || next == '}') { EmitText(next.ToString()); i++; continue; }
                if (next == '*') { state.InSkipDestination = true; i++; continue; }
                if (next == '~') { EmitText("\u00A0"); i++; continue; }
                if (next == '\'')
                {
                    if (i + 2 < rtf.Length &&
                        int.TryParse(rtf.AsSpan(i + 1, 2), System.Globalization.NumberStyles.HexNumber, null, out int b))
                    {
                        if (skipChars > 0) skipChars--;
                        else EmitText(win1252.GetString([(byte)b]));
                        i += 3;
                    }
                    else i++;
                    continue;
                }

                var wordSb = new StringBuilder();
                while (i < rtf.Length && char.IsAsciiLetter(rtf[i])) wordSb.Append(rtf[i++]);
                string word = wordSb.ToString();

                int sign = 1;
                if (i < rtf.Length && rtf[i] == '-') { sign = -1; i++; }
                var numSb = new StringBuilder();
                while (i < rtf.Length && char.IsAsciiDigit(rtf[i])) numSb.Append(rtf[i++]);
                bool hasNum = numSb.Length > 0;
                int param = hasNum && int.TryParse(numSb.ToString(), out int pv) ? sign * pv : 0;
                if (i < rtf.Length && rtf[i] == ' ') i++;

                if (state.ActiveDestination == "colortbl")
                {
                    if (word == "red") { cR = Math.Clamp(param, 0, 255); colorHasValue = true; }
                    else if (word == "green") { cG = Math.Clamp(param, 0, 255); colorHasValue = true; }
                    else if (word == "blue") { cB = Math.Clamp(param, 0, 255); colorHasValue = true; }
                    continue;
                }

                switch (word)
                {
                    case "fonttbl": state.ActiveDestination = "fonttbl"; state.InSkipDestination = true; break;
                    case "colortbl": state.ActiveDestination = "colortbl"; state.InSkipDestination = true; colors.Clear(); break;
                    case "stylesheet":
                    case "info":
                    case "pict":
                    case "header":
                    case "footer":
                    case "object":
                    case "pntext":
                    case "listtext":
                        state.InSkipDestination = true;
                        break;
                    case "f" when state.ActiveDestination == "fonttbl":
                        if (parsingFontIdx >= 0 && fontTblBuf.Length > 0)
                            fonts[parsingFontIdx] = fontTblBuf.ToString().Trim(';', ' ');
                        parsingFontIdx = param;
                        fontTblBuf.Clear();
                        break;
                    case "f": state.FontIndex = param; state.FontFamily = null; break;
                    case "fs" when param > 0: state.FontSizePt = param / 2.0; break;
                    case "b": state.IsBold = !hasNum || param != 0; break;
                    case "i": state.IsItalic = !hasNum || param != 0; break;
                    case "ul": state.IsUnderline = !hasNum || param != 0; break;
                    case "ulnone": state.IsUnderline = false; break;
                    case "strike": state.IsStrike = !hasNum || param != 0; break;
                    case "super": state.IsSuper = true; state.IsSub = false; break;
                    case "sub": state.IsSub = true; state.IsSuper = false; break;
                    case "nosupersub": state.IsSuper = false; state.IsSub = false; break;
                    case "cf": state.ForeColorIndex = param; break;
                    case "highlight":
                    case "chcbpat": state.HighlightColorIndex = param; break;
                    case "uc": state.UnicodeSkipCount = Math.Max(0, param); break;
                    case "u":
                        int codePoint = param < 0 ? param + 65536 : param;
                        if (codePoint is >= 0 and <= 0xFFFF) EmitText(((char)codePoint).ToString());
                        skipChars = state.UnicodeSkipCount;
                        break;
                    case "ql": curPara.Alignment = FlowTextAlignment.Left; break;
                    case "qc": curPara.Alignment = FlowTextAlignment.Center; break;
                    case "qr": curPara.Alignment = FlowTextAlignment.Right; break;
                    case "qj": curPara.Alignment = FlowTextAlignment.Justify; break;
                    case "outlinelevel": curOutlineLevel = param; break;
                    case "tab": EmitText("\t"); break;
                    case "line": EmitText("\n"); break;
                    case "par":
                        FlushParagraph(isTableCell: inTableRow);
                        if (inTableRow) cellBuffer.Append('\n');
                        break;
                    case "page":
                        if (curPara.PlainText.Length > 0) FlushParagraph();
                        doc.Blocks.Add(new FlowPageBreakBlock());
                        break;
                    case "trowd":
                        inTableRow = true;
                        currentRowCells.Clear();
                        cellBuffer.Clear();
                        break;
                    case "intbl":
                        inTableRow = true;
                        break;
                    case "cell":
                        cellBuffer.Append(curPara.PlainText);
                        currentRowCells.Add(cellBuffer.ToString().TrimEnd('\n'));
                        cellBuffer.Clear();
                        curPara = new FlowParagraphBlock();
                        break;
                    case "row":
                        if (currentRowCells.Count > 0)
                        {
                            var tr = new FlowTableRow();
                            foreach (string ctText in currentRowCells)
                                tr.Cells.Add(new FlowTableCell { Text = ctText });
                            pendingTable.Add(tr);
                            currentRowCells.Clear();
                        }
                        inTableRow = false;
                        break;
                    case "plain":
                        state.IsBold = state.IsItalic = state.IsUnderline = state.IsStrike = state.IsSuper = state.IsSub = false;
                        state.FontSizePt = 11.0;
                        state.ForeColorIndex = state.HighlightColorIndex = 0;
                        break;
                    case "pard":
                        curPara.Alignment = FlowTextAlignment.Left;
                        curOutlineLevel = -1;
                        inTableRow = false;
                        break;
                    case "paperw" when param > 1000:
                        doc.PageSettings.PaperSize = PaperSizePreset.Custom;
                        doc.PageSettings.CustomWidthPt = param / 20.0;
                        break;
                    case "paperh" when param > 1000:
                        doc.PageSettings.PaperSize = PaperSizePreset.Custom;
                        doc.PageSettings.CustomHeightPt = param / 20.0;
                        break;
                    case "margl" when param >= 0: doc.PageSettings.MarginLeftPt = param / 20.0; break;
                    case "margr" when param >= 0: doc.PageSettings.MarginRightPt = param / 20.0; break;
                    case "margt" when param >= 0: doc.PageSettings.MarginTopPt = param / 20.0; break;
                    case "margb" when param >= 0: doc.PageSettings.MarginBottomPt = param / 20.0; break;
                }
                continue;
            }

            EmitText(ch.ToString());
            i++;
        }

        if (pendingTable.Count > 0)
            doc.Blocks.Add(new FlowTableBlock { Rows = [.. pendingTable] });
        if (curPara.PlainText.Length > 0 || doc.Blocks.Count == 0)
        {
            ApplyHeadingHeuristic(curPara, curOutlineLevel);
            curPara.MergeAdjacentRuns();
            doc.Blocks.Add(curPara);
        }

        doc.BaselinePageSettings = doc.PageSettings.Clone();
        return doc;
    }

    private static void ApplyHeadingHeuristic(FlowParagraphBlock p, int outlineLevel)
    {
        if (outlineLevel is >= 0 and <= 5)
        {
            p.StyleId = outlineLevel switch
            {
                0 => FlowStyleIds.Heading1,
                1 => FlowStyleIds.Heading2,
                2 => FlowStyleIds.Heading3,
                3 => FlowStyleIds.Heading4,
                4 => FlowStyleIds.Heading5,
                _ => FlowStyleIds.Heading6
            };
        }
    }
}
