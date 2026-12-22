using SkiaSharp;

namespace PdfStudio.Core.Documents;

/// <summary>
/// Abstraction for documents capable of rendering pages for print preview and physical printing.
/// </summary>
public interface IPrintableDocument
{
    string DocumentName { get; }
    int PageCount { get; }
    (double WidthPoints, double HeightPoints) GetPageSizePoints(int zeroBasedPageIndex);
    Task<SKBitmap> RenderPageForPrintAsync(int zeroBasedPageIndex, int dpi = 300, CancellationToken ct = default);
}
