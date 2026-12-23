using System.Net;
using System.Text.RegularExpressions;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.Core.Formats.Html;

/// <summary>
/// Safe zero-dependency HTML/XHTML-to-FlowDocument converter used by the live HTML previewer
/// and the native EPUB 2/3 chapter reader. Strips scripts, styles, and head metadata cleanly.
/// </summary>
public static partial class HtmlToFlowConverter
{
    private static readonly HashSet<string> VoidTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"
    };

    public static FlowDocument Convert(string html, Func<string, byte[]?>? imageResolver = null, string? defaultFont = null)
    {
        var doc = FlowDocument.CreateBlank(defaultFont ?? "Calibri");
        doc.Blocks.Clear();

        string cleaned = StripNoiseRegex().Replace(html ?? string.Empty, string.Empty);
        var state = new ParseState(doc.Blocks, imageResolver);
        state.Parse(cleaned);
        state.FlushParagraph();

        if (doc.Blocks.Count == 0)
            doc.Blocks.Add(new FlowParagraphBlock());

        doc.BaselinePageSettings = doc.PageSettings.Clone();
        return doc;
    }

    private sealed class ParseState(List<FlowBlock> blocks, Func<string, byte[]?>? imageResolver)
    {
        private FlowParagraphBlock? _para;
        private readonly Stack<InlineFlags> _inlineStack = new();
        private readonly Stack<FlowListKind> _listStack = new();
        private bool _inPre;
        private bool _inTable;
        private FlowTableBlock? _table;
        private FlowTableRow? _row;
        private FlowTableCell? _cell;

        private readonly record struct InlineFlags(bool Bold, bool Italic, bool Underline, bool Strike, bool Code, string? Href);
        private InlineFlags CurrentFlags => _inlineStack.Count > 0 ? _inlineStack.Peek() : default;

        public void Parse(string html)
        {
            int pos = 0;
            while (pos < html.Length)
            {
                int lt = html.IndexOf('<', pos);
                if (lt < 0)
                {
                    EmitText(html[pos..]);
                    break;
                }
                if (lt > pos)
                    EmitText(html[pos..lt]);

                if (html.AsSpan(lt).StartsWith("<!--"))
                {
                    int endComment = html.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                    pos = endComment < 0 ? html.Length : endComment + 3;
                    continue;
                }

                int gt = html.IndexOf('>', lt + 1);
                if (gt < 0) break;
                string tagInner = html[(lt + 1)..gt].Trim();
                pos = gt + 1;
                if (tagInner.Length == 0 || tagInner[0] is '!' or '?') continue;

                bool isClosing = tagInner[0] == '/';
                bool isSelfClosing = tagInner.EndsWith('/');
                if (isClosing) tagInner = tagInner[1..].Trim();
                if (isSelfClosing) tagInner = tagInner[..^1].Trim();

                int sp = tagInner.IndexOfAny([' ', '\t', '\r', '\n']);
                string tagName = (sp < 0 ? tagInner : tagInner[..sp]).ToLowerInvariant();
                string attrs = sp < 0 ? string.Empty : tagInner[(sp + 1)..];

                if (isClosing) HandleClose(tagName);
                else HandleOpen(tagName, attrs, isSelfClosing || VoidTags.Contains(tagName));
            }
        }

        private void HandleOpen(string tag, string attrs, bool selfClosing)
        {
            switch (tag)
            {
                case "h1": case "h2": case "h3": case "h4": case "h5": case "h6":
                    FlushParagraph();
                    _para = new FlowParagraphBlock { StyleId = $"Heading{tag[1]}" };
                    break;
                case "p":
                case "div":
                case "section":
                case "article":
                case "header":
                case "footer":
                    FlushParagraph();
                    if (_inTable && _cell is not null) break;
                    _para = new FlowParagraphBlock { StyleId = FlowStyleIds.Normal };
                    break;
                case "blockquote":
                    FlushParagraph();
                    _para = new FlowParagraphBlock { StyleId = FlowStyleIds.Quote };
                    break;
                case "pre":
                    FlushParagraph();
                    _inPre = true;
                    _para = new FlowParagraphBlock { StyleId = FlowStyleIds.Code };
                    break;
                case "ul":
                    FlushParagraph();
                    _listStack.Push(FlowListKind.Bullet);
                    break;
                case "ol":
                    FlushParagraph();
                    _listStack.Push(FlowListKind.Numbered);
                    break;
                case "li":
                    FlushParagraph();
                    _para = new FlowParagraphBlock
                    {
                        ListKind = _listStack.Count > 0 ? _listStack.Peek() : FlowListKind.Bullet,
                        ListLevel = Math.Clamp(_listStack.Count - 1, 0, 5)
                    };
                    break;
                case "br":
                    EnsurePara().Runs.Add(BuildRun("\n"));
                    break;
                case "hr":
                    FlushParagraph();
                    blocks.Add(new FlowHorizontalRuleBlock());
                    break;
                case "img":
                {
                    string? src = ExtractAttr(attrs, "src");
                    byte[]? bytes = src is not null ? imageResolver?.Invoke(src) : null;
                    if (bytes is { Length: > 0 })
                    {
                        FlushParagraph();
                        blocks.Add(new FlowImageBlock
                        {
                            ImageBytes = bytes,
                            MimeType = Odf.OdtXmlHelpers.ExtensionToMimeType(src!),
                            AltText = ExtractAttr(attrs, "alt") ?? string.Empty
                        });
                    }
                    break;
                }
                case "table":
                    FlushParagraph();
                    _inTable = true;
                    _table = new FlowTableBlock();
                    break;
                case "tr":
                    if (_inTable) _row = new FlowTableRow();
                    break;
                case "th":
                case "td":
                    if (_inTable)
                    {
                        _cell = new FlowTableCell { ShadingHex = tag == "th" ? "#F3F4F6" : null };
                        _para = new FlowParagraphBlock();
                        if (tag == "th") _inlineStack.Push(CurrentFlags with { Bold = true });
                    }
                    break;
                case "b": case "strong":
                    if (!selfClosing) _inlineStack.Push(CurrentFlags with { Bold = true });
                    break;
                case "i": case "em":
                    if (!selfClosing) _inlineStack.Push(CurrentFlags with { Italic = true });
                    break;
                case "u":
                    if (!selfClosing) _inlineStack.Push(CurrentFlags with { Underline = true });
                    break;
                case "s": case "del": case "strike":
                    if (!selfClosing) _inlineStack.Push(CurrentFlags with { Strike = true });
                    break;
                case "code":
                    if (!selfClosing) _inlineStack.Push(CurrentFlags with { Code = true });
                    break;
                case "a":
                    if (!selfClosing) _inlineStack.Push(CurrentFlags with { Href = ExtractAttr(attrs, "href") });
                    break;
            }
        }

        private void HandleClose(string tag)
        {
            switch (tag)
            {
                case "h1": case "h2": case "h3": case "h4": case "h5": case "h6":
                case "p": case "blockquote": case "li":
                    FlushParagraph();
                    break;
                case "pre":
                    FlushParagraph();
                    _inPre = false;
                    break;
                case "ul": case "ol":
                    FlushParagraph();
                    if (_listStack.Count > 0) _listStack.Pop();
                    break;
                case "b": case "strong": case "i": case "em": case "u":
                case "s": case "del": case "strike": case "code": case "a":
                    if (_inlineStack.Count > 0) _inlineStack.Pop();
                    break;
                case "th":
                case "td":
                    if (tag == "th" && _inlineStack.Count > 0) _inlineStack.Pop();
                    if (_cell is not null)
                    {
                        if (_para is not null && _para.PlainText.Length > 0)
                        {
                            _para.MergeAdjacentRuns();
                            _cell.Paragraphs = [_para];
                        }
                        _para = null;
                        _row?.Cells.Add(_cell);
                        _cell = null;
                    }
                    break;
                case "tr":
                    if (_row is { Cells.Count: > 0 }) _table?.Rows.Add(_row);
                    _row = null;
                    break;
                case "table":
                    if (_table is { Rows.Count: > 0 }) blocks.Add(_table);
                    _table = null;
                    _inTable = false;
                    break;
            }
        }

        private void EmitText(string raw)
        {
            string decoded = WebUtility.HtmlDecode(raw);
            if (!_inPre)
            {
                decoded = WhitespaceRegex().Replace(decoded, " ");
                if (decoded.Length == 0 || (decoded == " " && (_para is null || _para.PlainText.Length == 0)))
                    return;
            }
            EnsurePara().Runs.Add(BuildRun(decoded));
        }

        private FlowParagraphBlock EnsurePara() => _para ??= new FlowParagraphBlock();

        private FlowRun BuildRun(string text)
        {
            var f = CurrentFlags;
            return new FlowRun
            {
                Text = text,
                IsBold = f.Bold,
                IsItalic = f.Italic,
                UnderlineStyle = f.Underline ? FlowUnderlineStyle.Single : FlowUnderlineStyle.None,
                IsStrikethrough = f.Strike,
                FontFamily = f.Code ? "Cascadia Mono" : null,
                HighlightHex = f.Code ? "#F3F4F6" : null,
                HyperlinkUri = f.Href
            };
        }

        public void FlushParagraph()
        {
            if (_para is null || _inTable) return;
            if (_para.PlainText.Trim().Length > 0)
            {
                _para.MergeAdjacentRuns();
                blocks.Add(_para);
            }
            _para = null;
        }
    }

    private static string? ExtractAttr(string attrs, string name)
    {
        var m = Regex.Match(attrs, $@"\b{name}\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        return m.Groups[1].Success ? m.Groups[1].Value
            : m.Groups[2].Success ? m.Groups[2].Value
            : m.Groups[3].Value;
    }

    [GeneratedRegex(@"<(script|style|head)\b[^>]*>.*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex StripNoiseRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
