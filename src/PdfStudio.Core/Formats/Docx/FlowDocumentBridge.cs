using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.Core.Formats.Docx;

/// <summary>
/// Bridges legacy <see cref="RichDocModel"/> instances and the full <see cref="FlowDocument"/> DOM
/// so existing tests and callers remain seamlessly compatible.
/// </summary>
public static class FlowDocumentBridge
{
    public static FlowDocument ToFlowDocument(RichDocModel model)
    {
        var doc = new FlowDocument
        {
            OriginalPackageBytes = model.OriginalPackageBytes,
            HasUnsupportedElements = model.HasUnsupportedElements,
            UnsupportedElementsWarning = model.UnsupportedElementsWarning
        };
        doc.BaselinePageSettings = doc.PageSettings.Clone();

        foreach (var b in model.Blocks)
        {
            doc.Blocks.Add(ToFlowBlock(b));
        }

        if (doc.Blocks.Count == 0) doc.Blocks.Add(new FlowParagraphBlock());
        return doc;
    }

    public static FlowBlock ToFlowBlock(RichDocBlock b)
    {
        if (b.Kind == RichDocBlockKind.Table)
        {
            var table = new FlowTableBlock
            {
                Id = b.Id,
                SourceBodyElementIndex = b.SourceBodyElementIndex,
                HasEmbeddedNonTextElements = b.HasEmbeddedNonTextElements,
                Rows = b.TableRows.Select(r => new FlowTableRow
                {
                    Cells = r.Select(cellText => new FlowTableCell { Text = cellText }).ToList()
                }).ToList()
            };
            if (b.BaselineSnapshot is not null) table.BaselineSnapshot = ToFlowBlock(b.BaselineSnapshot);
            return table;
        }

        var para = new FlowParagraphBlock
        {
            Id = b.Id,
            SourceBodyElementIndex = b.SourceBodyElementIndex,
            HasEmbeddedNonTextElements = b.HasEmbeddedNonTextElements,
            StyleId = b.Kind switch
            {
                RichDocBlockKind.Heading1 => FlowStyleIds.Heading1,
                RichDocBlockKind.Heading2 => FlowStyleIds.Heading2,
                RichDocBlockKind.Heading3 => FlowStyleIds.Heading3,
                _ => FlowStyleIds.Normal
            },
            ListKind = b.Kind switch
            {
                RichDocBlockKind.BulletItem => FlowListKind.Bullet,
                RichDocBlockKind.NumberedItem => FlowListKind.Numbered,
                _ => FlowListKind.None
            },
            Runs = b.Runs.Count > 0
                ? b.Runs.Select(r => new FlowRun
                {
                    Text = r.Text,
                    IsBold = r.IsBold,
                    IsItalic = r.IsItalic,
                    IsUnderline = r.IsUnderline,
                    HyperlinkUri = r.HyperlinkUri,
                    OriginalRunPropertiesXml = r.OriginalRunPropertiesXml
                }).ToList()
                : [new FlowRun { Text = b.Text, IsBold = b.IsBold, IsItalic = b.IsItalic, IsUnderline = b.IsUnderline }]
        };
        if (b.BaselineSnapshot is not null) para.BaselineSnapshot = ToFlowBlock(b.BaselineSnapshot);
        return para;
    }

    public static RichDocModel ToRichDocModel(FlowDocument doc)
    {
        var model = new RichDocModel
        {
            OriginalPackageBytes = doc.OriginalPackageBytes,
            HasUnsupportedElements = doc.HasUnsupportedElements,
            UnsupportedElementsWarning = doc.UnsupportedElementsWarning
        };
        foreach (var b in doc.Blocks)
        {
            if (b is FlowTableBlock t)
            {
                model.Blocks.Add(new RichDocBlock
                {
                    Id = t.Id,
                    Kind = RichDocBlockKind.Table,
                    SourceBodyElementIndex = t.SourceBodyElementIndex,
                    HasEmbeddedNonTextElements = t.HasEmbeddedNonTextElements,
                    TableRows = t.Rows.Select(r => r.Cells.Select(c => c.Text).ToList()).ToList()
                });
            }
            else if (b is FlowParagraphBlock p)
            {
                model.Blocks.Add(new RichDocBlock
                {
                    Id = p.Id,
                    Kind = p.ListKind == FlowListKind.Bullet ? RichDocBlockKind.BulletItem
                        : p.ListKind == FlowListKind.Numbered ? RichDocBlockKind.NumberedItem
                        : p.StyleId switch
                        {
                            FlowStyleIds.Heading1 or FlowStyleIds.Title => RichDocBlockKind.Heading1,
                            FlowStyleIds.Heading2 or FlowStyleIds.Subtitle => RichDocBlockKind.Heading2,
                            FlowStyleIds.Heading3 => RichDocBlockKind.Heading3,
                            _ => RichDocBlockKind.Paragraph
                        },
                    SourceBodyElementIndex = p.SourceBodyElementIndex,
                    HasEmbeddedNonTextElements = p.HasEmbeddedNonTextElements,
                    Runs = p.Runs.Select(r => new RichDocRun
                    {
                        Text = r.Text,
                        IsBold = r.IsBold,
                        IsItalic = r.IsItalic,
                        IsUnderline = r.IsUnderline,
                        HyperlinkUri = r.HyperlinkUri,
                        OriginalRunPropertiesXml = r.OriginalRunPropertiesXml
                    }).ToList()
                });
            }
        }
        return model;
    }
}
