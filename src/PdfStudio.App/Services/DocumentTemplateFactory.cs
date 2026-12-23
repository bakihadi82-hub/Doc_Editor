using PdfSharpCore.Pdf;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Formats.Docx;

namespace PdfStudio.App.Services;

/// <summary>
/// Builds working built-in Office document templates using the full <see cref="FlowDocument"/> DOM.
/// </summary>
public static class DocumentTemplateFactory
{
    public static FlowDocument BuildFlowTemplate(string templateId, string defaultFont = "Calibri")
    {
        var doc = FlowDocument.CreateBlank(defaultFont);
        doc.Blocks.Clear();
        doc.PageSettings.ShowPageNumbers = true;

        switch (templateId.ToLowerInvariant())
        {
            case "business-letter":
                doc.Blocks.Add(StyledPara("Your Name", FlowStyleIds.Title));
                doc.Blocks.Add(StyledPara("123 Main Street · City, State 00000 · name@example.com", FlowStyleIds.Subtitle));
                doc.Blocks.Add(new FlowHorizontalRuleBlock { ColorHex = "#185ABD", ThicknessPt = 1.5 });
                doc.Blocks.Add(StyledPara(DateTime.Now.ToString("MMMM d, yyyy"), FlowStyleIds.Normal, spaceBefore: 8));
                doc.Blocks.Add(StyledPara("Recipient Name\nCompany Name\nStreet Address\nCity, State 00000", FlowStyleIds.Normal, spaceAfter: 10));
                doc.Blocks.Add(StyledPara("Dear Recipient,", FlowStyleIds.Normal, spaceAfter: 8));
                doc.Blocks.Add(StyledPara("Write the opening paragraph of your letter here, clearly stating the purpose of your correspondence.", FlowStyleIds.Normal, spaceAfter: 8));
                doc.Blocks.Add(StyledPara("Use additional paragraphs to provide supporting details, timelines, or requested next steps.", FlowStyleIds.Normal, spaceAfter: 12));
                doc.Blocks.Add(StyledPara("Sincerely,\n\nYour Name", FlowStyleIds.Normal));
                break;

            case "report":
                doc.PageSettings.HeaderText = "Quarterly Report";
                doc.Blocks.Add(StyledPara("Quarterly Report", FlowStyleIds.Title));
                doc.Blocks.Add(StyledPara($"Prepared on {DateTime.Now:MMMM d, yyyy}", FlowStyleIds.Subtitle));
                doc.Blocks.Add(new FlowHorizontalRuleBlock { ColorHex = "#D6D6D6", ThicknessPt = 1 });
                doc.Blocks.Add(StyledPara("Executive Summary", FlowStyleIds.Heading1));
                doc.Blocks.Add(StyledPara("Summarize the primary outcomes, metrics, and recommendations for stakeholders.", FlowStyleIds.Normal));
                doc.Blocks.Add(StyledPara("Key Highlights", FlowStyleIds.Heading2));
                doc.Blocks.Add(ListPara("Milestone completed ahead of schedule", FlowListKind.Bullet));
                doc.Blocks.Add(ListPara("Operational efficiency improved", FlowListKind.Bullet));
                doc.Blocks.Add(StyledPara("Metrics Overview", FlowStyleIds.Heading2));
                doc.Blocks.Add(BuildStyledTable([
                    ["Metric", "Target", "Actual"],
                    ["Revenue", "$100,000", "$104,500"],
                    ["Customer Satisfaction", "92%", "95%"]
                ]));
                break;

            case "meeting-notes":
                doc.PageSettings.HeaderText = "Meeting Notes";
                doc.Blocks.Add(StyledPara("Meeting Notes", FlowStyleIds.Title));
                doc.Blocks.Add(StyledPara($"Date: {DateTime.Now:MMMM d, yyyy}   |   Attendees: Name 1, Name 2", FlowStyleIds.Subtitle));
                doc.Blocks.Add(StyledPara("Agenda", FlowStyleIds.Heading2));
                doc.Blocks.Add(ListPara("Review project status", FlowListKind.Numbered));
                doc.Blocks.Add(ListPara("Discuss open blockers", FlowListKind.Numbered));
                doc.Blocks.Add(ListPara("Confirm next steps", FlowListKind.Numbered));
                doc.Blocks.Add(StyledPara("Action Items", FlowStyleIds.Heading2));
                doc.Blocks.Add(BuildStyledTable([
                    ["Task", "Owner", "Due Date"],
                    ["Follow up on specification", "Owner Name", "TBD"],
                    ["Share updated draft", "Owner Name", "TBD"]
                ]));
                break;

            case "invoice":
                doc.PageSettings.FooterText = "Thank you for your business.";
                doc.Blocks.Add(StyledPara("INVOICE", FlowStyleIds.Title));
                doc.Blocks.Add(StyledPara($"Invoice #: 1001   |   Date: {DateTime.Now:MMMM d, yyyy}   |   Due: Net 30", FlowStyleIds.Subtitle));
                doc.Blocks.Add(new FlowHorizontalRuleBlock { ColorHex = "#185ABD", ThicknessPt = 1.5 });
                doc.Blocks.Add(StyledPara("Bill To", FlowStyleIds.Heading2));
                doc.Blocks.Add(StyledPara("Client Name\nClient Company\nClient Address", FlowStyleIds.Normal));
                doc.Blocks.Add(StyledPara("Line Items", FlowStyleIds.Heading2));
                doc.Blocks.Add(BuildStyledTable([
                    ["Description", "Qty", "Rate", "Amount"],
                    ["Consulting Services", "10", "$150.00", "$1,500.00"],
                    ["Design Review", "2", "$150.00", "$300.00"],
                    ["Total", "", "", "$1,800.00"]
                ]));
                break;

            default:
                doc.Blocks.Add(new FlowParagraphBlock { StyleId = FlowStyleIds.Normal });
                break;
        }

        doc.BaselinePageSettings = doc.PageSettings.Clone();
        return doc;
    }

    public static RichDocModel BuildRichDocTemplate(string templateId)
        => FlowDocumentBridge.ToRichDocModel(BuildFlowTemplate(templateId));

    public static void CreateBlankPdfFile(string outputPath)
    {
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = 612;
        page.Height = 792;
        doc.Save(outputPath);
    }

    private static FlowParagraphBlock StyledPara(string text, string styleId, double spaceBefore = 0, double spaceAfter = 6) => new()
    {
        StyleId = styleId,
        SpaceBeforePt = spaceBefore,
        SpaceAfterPt = spaceAfter,
        Runs = [new FlowRun { Text = text }]
    };

    private static FlowParagraphBlock ListPara(string text, FlowListKind kind) => new()
    {
        StyleId = FlowStyleIds.Normal,
        ListKind = kind,
        SpaceAfterPt = 3,
        Runs = [new FlowRun { Text = text }]
    };

    private static FlowTableBlock BuildStyledTable(string[][] rows)
    {
        var table = new FlowTableBlock { BorderColorHex = "#C6C6C6" };
        for (int r = 0; r < rows.Length; r++)
        {
            var row = new FlowTableRow();
            foreach (string cellText in rows[r])
            {
                var p = new FlowParagraphBlock
                {
                    StyleId = FlowStyleIds.Normal,
                    SpaceAfterPt = 1,
                    Runs = [new FlowRun { Text = cellText, IsBold = r == 0 }]
                };
                row.Cells.Add(new FlowTableCell
                {
                    ShadingHex = r == 0 ? "#F3F4F6" : null,
                    Paragraphs = [p]
                });
            }
            table.Rows.Add(row);
        }
        return table;
    }
}
