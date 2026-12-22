using PdfStudio.Core.Documents;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Export;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Formats.Html;
using PdfStudio.Core.Formats.Odf;
using PdfStudio.Core.Formats.Pptx;
using PdfStudio.Core.Formats.Rtf;
using SkiaSharp;

namespace PdfStudio.Editing.PdfSharp;

/// <summary>
/// Default cross-format export service implementing the full matrix in ARCHITECTURE_AND_FORMATS.md.
/// Every output write uses atomic temp-file + verify + replace semantics.
/// </summary>
public sealed class DocumentExportService : IExportService
{
    public static DocumentExportService Default { get; } = new();

    public IReadOnlyList<ExportFormat> GetSupportedTargets(DocumentFormatKind kind) => kind switch
    {
        DocumentFormatKind.RichDocument =>
            [ExportFormat.Pdf, ExportFormat.Docx, ExportFormat.Odt, ExportFormat.Rtf, ExportFormat.Html, ExportFormat.Markdown, ExportFormat.PlainText],
        DocumentFormatKind.Spreadsheet =>
            [ExportFormat.Pdf, ExportFormat.Xlsx, ExportFormat.Ods, ExportFormat.Csv, ExportFormat.Tsv],
        DocumentFormatKind.MarkdownText =>
            [ExportFormat.Pdf, ExportFormat.Docx, ExportFormat.Html, ExportFormat.Markdown, ExportFormat.PlainText],
        DocumentFormatKind.Presentation =>
            [ExportFormat.Pdf, ExportFormat.Png],
        DocumentFormatKind.Image =>
            [ExportFormat.Pdf, ExportFormat.Png, ExportFormat.Jpeg, ExportFormat.Webp, ExportFormat.Bmp],
        DocumentFormatKind.Pdf =>
            [ExportFormat.Pdf, ExportFormat.Png, ExportFormat.Jpeg, ExportFormat.PlainText],
        _ => []
    };

    public async Task<ExportResult> ExportFlowDocumentAsync(FlowDocument document, ExportFormat format, string targetPath, CancellationToken ct = default)
    {
        switch (format)
        {
            case ExportFormat.Pdf:
                await PdfFormatExporter.ExportFlowDocumentAsync(document, targetPath, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported PDF");
            case ExportFormat.Docx:
                await RichDocService.SaveFlowAtomicAsync(EnsureExtension(targetPath, ".docx"), document.Clone(includeBaselines: true), ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported DOCX");
            case ExportFormat.Odt:
                await OdtDocumentService.SaveAtomicAsync(targetPath, document, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported ODT");
            case ExportFormat.Rtf:
                await RtfDocumentService.SaveAtomicAsync(targetPath, document, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported RTF");
            case ExportFormat.Html:
            {
                string body = FlowClipboardCodec.SerializeHtmlFragment(document.Blocks, document.StyleSheet);
                string htmlDoc = $"<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"></head><body>\n{body}\n</body></html>";
                await MarkdownTextService.SaveAtomicAsync(targetPath, htmlDoc, "UTF-8", "LF", ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported HTML");
            }
            case ExportFormat.Markdown:
                await MarkdownTextService.SaveAtomicAsync(targetPath, FlowMarkdownConverter.ToMarkdown(document), "UTF-8", "LF", ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported Markdown");
            case ExportFormat.PlainText:
                await MarkdownTextService.SaveAtomicAsync(targetPath, FlowClipboardCodec.SerializePlainText(document.Blocks), "UTF-8", "LF", ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported TXT");
            default:
                return new ExportResult(false, targetPath, $"Export format {format} is not supported for rich documents.");
        }
    }

    public async Task<ExportResult> ExportSpreadsheetAsync(SpreadsheetWorkbookData workbook, ExportFormat format, string targetPath, string? sourceXlsxPath = null, CancellationToken ct = default)
    {
        switch (format)
        {
            case ExportFormat.Pdf:
                await PdfFormatExporter.ExportSpreadsheetAsync(workbook, targetPath, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported PDF");
            case ExportFormat.Xlsx:
            case ExportFormat.Ods:
            case ExportFormat.Csv:
            case ExportFormat.Tsv:
                await SpreadsheetService.SaveAtomicAsync(sourceXlsxPath, targetPath, workbook, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, $"Exported {format}");
            default:
                return new ExportResult(false, targetPath, $"Export format {format} is not supported for spreadsheets.");
        }
    }

    public async Task<ExportResult> ExportMarkdownOrHtmlAsync(string content, bool isHtml, ExportFormat format, string targetPath, string encodingName = "UTF-8", string lineEnding = "LF", CancellationToken ct = default)
    {
        switch (format)
        {
            case ExportFormat.Markdown:
                if (isHtml)
                {
                    var flow = HtmlToFlowConverter.Convert(content);
                    await MarkdownTextService.SaveAtomicAsync(targetPath, FlowMarkdownConverter.ToMarkdown(flow), encodingName, lineEnding, ct).ConfigureAwait(false);
                }
                else
                {
                    await MarkdownTextService.SaveAtomicAsync(targetPath, content, encodingName, lineEnding, ct).ConfigureAwait(false);
                }
                return new ExportResult(true, targetPath, "Exported Markdown");
            case ExportFormat.Html:
                if (isHtml)
                {
                    await MarkdownTextService.SaveAtomicAsync(targetPath, content, encodingName, lineEnding, ct).ConfigureAwait(false);
                }
                else
                {
                    string body = Markdig.Markdown.ToHtml(content ?? string.Empty);
                    string htmlDoc = $"<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"></head><body>\n{body}\n</body></html>";
                    await MarkdownTextService.SaveAtomicAsync(targetPath, htmlDoc, encodingName, lineEnding, ct).ConfigureAwait(false);
                }
                return new ExportResult(true, targetPath, "Exported HTML");
            case ExportFormat.PlainText:
                await MarkdownTextService.SaveAtomicAsync(targetPath, content, encodingName, lineEnding, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported TXT");
            case ExportFormat.Docx:
            {
                var flow = isHtml ? HtmlToFlowConverter.Convert(content) : FlowMarkdownConverter.FromMarkdown(content);
                await RichDocService.SaveFlowAtomicAsync(targetPath, flow, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported DOCX");
            }
            case ExportFormat.Pdf:
            {
                if (isHtml)
                {
                    await PdfFormatExporter.ExportFlowDocumentAsync(HtmlToFlowConverter.Convert(content), targetPath, ct).ConfigureAwait(false);
                }
                else
                {
                    await PdfFormatExporter.ExportFlowDocumentAsync(FlowMarkdownConverter.FromMarkdown(content), targetPath, ct).ConfigureAwait(false);
                }
                return new ExportResult(true, targetPath, "Exported PDF");
            }
            default:
                return new ExportResult(false, targetPath, $"Export format {format} is not supported for text documents.");
        }
    }

    public async Task<ExportResult> ExportPresentationAsync(PptxPresentationData deck, ExportFormat format, string targetPath, int activeSlideIndex = 0, CancellationToken ct = default)
    {
        switch (format)
        {
            case ExportFormat.Pdf:
                await PdfFormatExporter.ExportPresentationAsync(deck, targetPath, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported PDF");
            case ExportFormat.Png:
            {
                int idx = Math.Clamp(activeSlideIndex, 0, Math.Max(0, deck.Slides.Count - 1));
                var slide = deck.Slides[idx];
                int w = Math.Clamp((int)Math.Round(deck.SlideWidthPx * 2.0), 640, 2400);
                int h = Math.Clamp((int)Math.Round(deck.SlideHeightPx * 2.0), 360, 1600);
                using var bmp = PptxSlideRenderer.RenderSlide(deck, slide, w, h);
                await ImageDocumentService.SaveAtomicAsync(targetPath, bmp, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported slide PNG");
            }
            default:
                return new ExportResult(false, targetPath, $"Export format {format} is not supported for presentations.");
        }
    }

    public async Task<ExportResult> ExportImagesAsync(IReadOnlyList<SKBitmap> frames, ExportFormat format, string targetPath, CancellationToken ct = default)
    {
        if (frames.Count == 0)
            return new ExportResult(false, targetPath, "No image frames loaded.");

        switch (format)
        {
            case ExportFormat.Pdf:
                await PdfFormatExporter.ExportImagesAsync(frames, targetPath, ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, "Exported PDF");
            case ExportFormat.Png:
            case ExportFormat.Jpeg:
            case ExportFormat.Webp:
            case ExportFormat.Bmp:
                await ImageDocumentService.SaveAtomicAsync(targetPath, frames[0], ct).ConfigureAwait(false);
                return new ExportResult(true, targetPath, $"Exported {format}");
            default:
                return new ExportResult(false, targetPath, $"Export format {format} is not supported for images.");
        }
    }

    private static string EnsureExtension(string path, string ext) =>
        Path.HasExtension(path) ? path : path + ext;
}
