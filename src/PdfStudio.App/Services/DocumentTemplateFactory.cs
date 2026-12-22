using PdfSharpCore.Pdf;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.Services;

/// <summary>
/// Builds working built-in Office document templates without requiring external files.
/// </summary>
public static class DocumentTemplateFactory
{
    public static RichDocModel BuildRichDocTemplate(string templateId)
    {
        var model = new RichDocModel();
        switch (templateId.ToLowerInvariant())
        {
            case "business-letter":
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading1, Text = "Your Name", IsBold = true });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "123 Main Street · City, State 00000 · name@example.com" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = DateTime.Now.ToString("MMMM d, yyyy") });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Recipient Name\nCompany Name\nStreet Address\nCity, State 00000" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Dear Recipient," });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Write the opening paragraph of your letter here, clearly stating the purpose of your correspondence." });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Use additional paragraphs to provide supporting details, dates, or next steps." });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Sincerely,\n\nYour Name" });
                break;

            case "report":
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading1, Text = "Quarterly Report", IsBold = true });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = $"Prepared on {DateTime.Now:MMMM d, yyyy}" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading2, Text = "Executive Summary", IsBold = true });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Summarize the primary outcomes, metrics, and recommendations for stakeholders." });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading2, Text = "Key Highlights", IsBold = true });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.BulletItem, Text = "Milestone completed ahead of schedule" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.BulletItem, Text = "Operational efficiency improved" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading2, Text = "Metrics Overview", IsBold = true });
                model.Blocks.Add(new RichDocBlock
                {
                    Kind = RichDocBlockKind.Table,
                    TableRows =
                    [
                        ["Metric", "Target", "Actual"],
                        ["Revenue", "$100,000", "$104,500"],
                        ["Customer Satisfaction", "92%", "95%"]
                    ]
                });
                break;

            case "meeting-notes":
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading1, Text = "Meeting Notes", IsBold = true });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = $"Date: {DateTime.Now:MMMM d, yyyy}   |   Attendees: Name 1, Name 2" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading2, Text = "Agenda", IsBold = true });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.NumberedItem, Text = "Review project status" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.NumberedItem, Text = "Discuss open blockers" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.NumberedItem, Text = "Confirm next steps" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading2, Text = "Action Items", IsBold = true });
                model.Blocks.Add(new RichDocBlock
                {
                    Kind = RichDocBlockKind.Table,
                    TableRows =
                    [
                        ["Task", "Owner", "Due Date"],
                        ["Follow up on specification", "Owner Name", "TBD"],
                        ["Share updated draft", "Owner Name", "TBD"]
                    ]
                });
                break;

            case "invoice":
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading1, Text = "INVOICE", IsBold = true });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = $"Invoice #: 1001   |   Date: {DateTime.Now:MMMM d, yyyy}   |   Due: Net 30" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading2, Text = "Bill To", IsBold = true });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Client Name\nClient Company\nClient Address" });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading2, Text = "Line Items", IsBold = true });
                model.Blocks.Add(new RichDocBlock
                {
                    Kind = RichDocBlockKind.Table,
                    TableRows =
                    [
                        ["Description", "Qty", "Rate", "Amount"],
                        ["Consulting Services", "10", "$150.00", "$1,500.00"],
                        ["Design Review", "2", "$150.00", "$300.00"],
                        ["Total", "", "", "$1,800.00"]
                    ]
                });
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Thank you for your business." });
                break;

            default:
                model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = string.Empty });
                break;
        }
        return model;
    }

    public static void CreateBlankPdfFile(string outputPath)
    {
        using var doc = new PdfDocument();
        var page = doc.AddPage();
        page.Width = 612;
        page.Height = 792;
        doc.Save(outputPath);
    }
}
