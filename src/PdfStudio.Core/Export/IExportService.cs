using PdfStudio.Core.Documents;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Formats.Pptx;
using SkiaSharp;

namespace PdfStudio.Core.Export;

/// <summary>
/// Unified cross-format export pipeline covering rich documents, spreadsheets, markdown/HTML,
/// presentations, and raster/vector images.
/// </summary>
public interface IExportService
{
    IReadOnlyList<ExportFormat> GetSupportedTargets(DocumentFormatKind kind);

    Task<ExportResult> ExportFlowDocumentAsync(FlowDocument document, ExportFormat format, string targetPath, CancellationToken ct = default);
    Task<ExportResult> ExportSpreadsheetAsync(SpreadsheetWorkbookData workbook, ExportFormat format, string targetPath, string? sourceXlsxPath = null, CancellationToken ct = default);
    Task<ExportResult> ExportMarkdownOrHtmlAsync(string content, bool isHtml, ExportFormat format, string targetPath, string encodingName = "UTF-8", string lineEnding = "LF", CancellationToken ct = default);
    Task<ExportResult> ExportPresentationAsync(PptxPresentationData deck, ExportFormat format, string targetPath, int activeSlideIndex = 0, CancellationToken ct = default);
    Task<ExportResult> ExportImagesAsync(IReadOnlyList<SKBitmap> frames, ExportFormat format, string targetPath, CancellationToken ct = default);
}
