using System.Text;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using PdfStudio.Core.Documents.Flow;
using MarkdigBlock = Markdig.Syntax.Block;
using MarkdigInline = Markdig.Syntax.Inlines.Inline;

namespace PdfStudio.Core.Formats;

/// <summary>
/// Bidirectional converter between Markdown and <see cref="FlowDocument"/> for cross-format exports
/// (.docx/.odt/.rtf ↔ .md and .md → .docx/.pdf).
/// </summary>
public static class FlowMarkdownConverter
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    public static string ToMarkdown(FlowDocument doc)
    {
        var sb = new StringBuilder();
        var listCounters = new int[6];

        foreach (var block in doc.Blocks)
        {
            if (block is FlowPageBreakBlock || block is FlowHorizontalRuleBlock)
            {
                Array.Clear(listCounters);
                sb.AppendLine("---");
                sb.AppendLine();
                continue;
            }
            if (block is FlowParagraphBlock p)
            {
                string prefix = FlowStyleIds.Normalize(p.StyleId) switch
                {
                    FlowStyleIds.Title or FlowStyleIds.Heading1 => "# ",
                    FlowStyleIds.Heading2 => "## ",
                    FlowStyleIds.Heading3 => "### ",
                    FlowStyleIds.Heading4 => "#### ",
                    FlowStyleIds.Heading5 => "##### ",
                    FlowStyleIds.Heading6 => "###### ",
                    FlowStyleIds.Quote => "> ",
                    _ => string.Empty
                };

                if (p.ListKind == FlowListKind.Bullet)
                {
                    Array.Clear(listCounters);
                    prefix = new string(' ', Math.Clamp(p.ListLevel, 0, 5) * 2) + "- ";
                }
                else if (p.ListKind == FlowListKind.Numbered)
                {
                    int lvl = Math.Clamp(p.ListLevel, 0, 5);
                    listCounters[lvl]++;
                    for (int j = lvl + 1; j < 6; j++) listCounters[j] = 0;
                    prefix = new string(' ', lvl * 2) + $"{listCounters[lvl]}. ";
                }
                else
                {
                    Array.Clear(listCounters);
                }

                string inline = SerializeRuns(p.Runs);
                if (FlowStyleIds.Normalize(p.StyleId) == FlowStyleIds.Code)
                {
                    sb.AppendLine("```");
                    sb.AppendLine(p.PlainText);
                    sb.AppendLine("```");
                }
                else
                {
                    sb.AppendLine(prefix + inline);
                }
                sb.AppendLine();
            }
            else if (block is FlowTableBlock tbl && tbl.Rows.Count > 0)
            {
                Array.Clear(listCounters);
                int cols = Math.Max(1, tbl.ColumnCount);
                for (int r = 0; r < tbl.Rows.Count; r++)
                {
                    sb.Append('|');
                    for (int c = 0; c < cols; c++)
                    {
                        string val = c < tbl.Rows[r].Cells.Count ? tbl.Rows[r].Cells[c].Text.Replace("\n", " ") : string.Empty;
                        sb.Append(' ').Append(val).Append(" |");
                    }
                    sb.AppendLine();
                    if (r == 0)
                    {
                        sb.Append('|');
                        for (int c = 0; c < cols; c++) sb.Append(" --- |");
                        sb.AppendLine();
                    }
                }
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    public static FlowDocument FromMarkdown(string markdown, string defaultFont = "Calibri")
    {
        var doc = FlowDocument.CreateBlank(defaultFont);
        doc.Blocks.Clear();

        var parsed = Markdown.Parse(markdown ?? string.Empty, Pipeline);
        foreach (var block in parsed)
            ConvertBlock(block, doc.Blocks, listLevel: -1, listKind: FlowListKind.None);

        if (doc.Blocks.Count == 0)
            doc.Blocks.Add(new FlowParagraphBlock());

        doc.BaselinePageSettings = doc.PageSettings.Clone();
        return doc;
    }

    private static string SerializeRuns(List<FlowRun> runs)
    {
        var sb = new StringBuilder();
        foreach (var r in runs)
        {
            if (string.IsNullOrEmpty(r.Text)) continue;
            string t = r.Text;
            if (r.IsBold && r.IsItalic) t = $"***{t}***";
            else if (r.IsBold) t = $"**{t}**";
            else if (r.IsItalic) t = $"*{t}*";
            if (r.IsStrikethrough) t = $"~~{t}~~";
            if (!string.IsNullOrWhiteSpace(r.HyperlinkUri)) t = $"[{t}]({r.HyperlinkUri})";
            sb.Append(t);
        }
        return sb.ToString();
    }

    private static void ConvertBlock(MarkdigBlock block, List<FlowBlock> target, int listLevel, FlowListKind listKind)
    {
        switch (block)
        {
            case HeadingBlock h:
            {
                var p = new FlowParagraphBlock { StyleId = $"Heading{Math.Clamp(h.Level, 1, 6)}" };
                AppendInlines(h.Inline, p.Runs, bold: false, italic: false, strike: false, code: false, href: null);
                p.MergeAdjacentRuns();
                target.Add(p);
                break;
            }
            case ParagraphBlock pb:
            {
                var p = new FlowParagraphBlock
                {
                    ListKind = listLevel >= 0 ? listKind : FlowListKind.None,
                    ListLevel = Math.Clamp(listLevel, 0, 5)
                };
                AppendInlines(pb.Inline, p.Runs, bold: false, italic: false, strike: false, code: false, href: null);
                p.MergeAdjacentRuns();
                target.Add(p);
                break;
            }
            case QuoteBlock qb:
            {
                var inner = new List<FlowBlock>();
                foreach (var child in qb) ConvertBlock(child, inner, -1, FlowListKind.None);
                foreach (var ib in inner)
                {
                    if (ib is FlowParagraphBlock p) p.StyleId = FlowStyleIds.Quote;
                    target.Add(ib);
                }
                break;
            }
            case CodeBlock cb:
            {
                target.Add(new FlowParagraphBlock
                {
                    StyleId = FlowStyleIds.Code,
                    Runs = [new FlowRun { Text = cb.Lines.ToString(), FontFamily = "Cascadia Mono" }]
                });
                break;
            }
            case ListBlock lb:
            {
                var nextKind = lb.IsOrdered ? FlowListKind.Numbered : FlowListKind.Bullet;
                int nextLevel = Math.Clamp(listLevel + 1, 0, 5);
                foreach (var itemObj in lb)
                {
                    if (itemObj is not ListItemBlock li) continue;
                    foreach (var sub in li) ConvertBlock(sub, target, nextLevel, nextKind);
                }
                break;
            }
            case ThematicBreakBlock:
                target.Add(new FlowHorizontalRuleBlock());
                break;
            case Table tbl:
            {
                var ft = new FlowTableBlock();
                foreach (var ro in tbl)
                {
                    if (ro is not TableRow tr) continue;
                    var fRow = new FlowTableRow();
                    foreach (var co in tr)
                    {
                        if (co is not TableCell tc) continue;
                        var cellBlocks = new List<FlowBlock>();
                        foreach (var sub in tc) ConvertBlock(sub, cellBlocks, -1, FlowListKind.None);
                        fRow.Cells.Add(new FlowTableCell
                        {
                            ShadingHex = tr.IsHeader ? "#F3F4F6" : null,
                            Paragraphs = cellBlocks.OfType<FlowParagraphBlock>().DefaultIfEmpty(new FlowParagraphBlock()).ToList()
                        });
                    }
                    ft.Rows.Add(fRow);
                }
                if (ft.Rows.Count > 0) target.Add(ft);
                break;
            }
        }
    }

    private static void AppendInlines(ContainerInline? container, List<FlowRun> target, bool bold, bool italic, bool strike, bool code, string? href)
    {
        if (container is null) return;
        foreach (MarkdigInline inline in container)
        {
            switch (inline)
            {
                case LiteralInline lit:
                    target.Add(new FlowRun
                    {
                        Text = lit.Content.ToString(),
                        IsBold = bold,
                        IsItalic = italic,
                        IsStrikethrough = strike,
                        FontFamily = code ? "Cascadia Mono" : null,
                        HighlightHex = code ? "#F3F4F6" : null,
                        HyperlinkUri = href
                    });
                    break;
                case CodeInline ci:
                    target.Add(new FlowRun { Text = ci.Content, FontFamily = "Cascadia Mono", HighlightHex = "#F3F4F6", HyperlinkUri = href });
                    break;
                case EmphasisInline ei:
                    bool nb = bold || ei.DelimiterCount >= 2 && ei.DelimiterChar is '*' or '_';
                    bool ni = italic || ei.DelimiterCount == 1 && ei.DelimiterChar is '*' or '_';
                    bool ns = strike || ei.DelimiterChar == '~';
                    AppendInlines(ei, target, nb, ni, ns, code, href);
                    break;
                case LinkInline li:
                    AppendInlines(li, target, bold, italic, strike, code, li.Url);
                    break;
                case LineBreakInline:
                    target.Add(new FlowRun { Text = "\n" });
                    break;
                case ContainerInline sub:
                    AppendInlines(sub, target, bold, italic, strike, code, href);
                    break;
            }
        }
    }
}
