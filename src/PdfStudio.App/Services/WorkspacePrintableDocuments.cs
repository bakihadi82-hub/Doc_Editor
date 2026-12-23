using PdfStudio.App.ViewModels;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Formats.Pptx;
using PdfStudio.Core.Rendering;
using PdfStudio.Rendering.Pdfium;
using SkiaSharp;

namespace PdfStudio.App.Services;

/// <summary>
/// Printable view over a PDF workspace, honoring staged rotations and inserted blank pages.
/// </summary>
public sealed class PdfPrintableDocument : IPrintableDocument, IAsyncDisposable
{
    private readonly PdfWorkspaceViewModel _workspace;
    private readonly Func<IPdfRenderEngine?> _activeEngineProvider;
    private readonly Func<Guid?> _loadedPdfTabIdProvider;
    private PdfiumRenderEngine? _fallbackEngine;
    private bool _disposed;

    public string DocumentName => _workspace.DisplayName;
    public int PageCount => Math.Max(0, _workspace.EditPlan.Entries.Count);

    public PdfPrintableDocument(
        PdfWorkspaceViewModel workspace,
        Func<IPdfRenderEngine?>? activeEngineProvider = null,
        Func<Guid?>? loadedPdfTabIdProvider = null)
    {
        _workspace = workspace;
        _activeEngineProvider = activeEngineProvider ?? (() => null);
        _loadedPdfTabIdProvider = loadedPdfTabIdProvider ?? (() => null);
    }

    public (double WidthPoints, double HeightPoints) GetPageSizePoints(int zeroBasedPageIndex)
    {
        if (zeroBasedPageIndex < 0 || zeroBasedPageIndex >= _workspace.EditPlan.Entries.Count)
            return (612, 792);

        StagedPageEntry entry = _workspace.EditPlan.Entries[zeroBasedPageIndex];
        return (Math.Max(72, entry.EffectiveWidthPoints), Math.Max(72, entry.EffectiveHeightPoints));
    }

    public async Task<SKBitmap> RenderPageForPrintAsync(int zeroBasedPageIndex, int dpi = 300, CancellationToken ct = default)
    {
        if (zeroBasedPageIndex < 0 || zeroBasedPageIndex >= _workspace.EditPlan.Entries.Count)
            throw new ArgumentOutOfRangeException(nameof(zeroBasedPageIndex));

        int clampedDpi = Math.Clamp(dpi, 36, 600);
        StagedPageEntry entry = _workspace.EditPlan.Entries[zeroBasedPageIndex];
        int targetW = Math.Max(1, (int)Math.Round(entry.EffectiveWidthPoints * clampedDpi / 72.0));
        int targetH = Math.Max(1, (int)Math.Round(entry.EffectiveHeightPoints * clampedDpi / 72.0));

        if (entry.SourcePageIndex is null)
        {
            var blank = new SKBitmap(new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul));
            using var canvas = new SKCanvas(blank);
            canvas.Clear(SKColors.White);
            canvas.Flush();
            return blank;
        }

        IPdfRenderEngine engine = await ResolveEngineAsync(ct).ConfigureAwait(false);
        var request = new RenderRequest(
            entry.SourcePageIndex.Value,
            targetW,
            targetH,
            entry.TotalRotationQuarterTurns,
            RenderPriority.VisibleViewport,
            ct);

        return await engine.RenderPageAsync(request).ConfigureAwait(false);
    }

    private async Task<IPdfRenderEngine> ResolveEngineAsync(CancellationToken ct)
    {
        IPdfRenderEngine? active = _activeEngineProvider();
        if (active is { IsOpen: true } && _loadedPdfTabIdProvider() == _workspace.TabId)
        {
            return active;
        }

        if (_fallbackEngine is null)
        {
            _fallbackEngine = new PdfiumRenderEngine();
            await _fallbackEngine.OpenAsync(_workspace.WorkingFilePath, _workspace.Password, ct).ConfigureAwait(false);
        }

        return _fallbackEngine;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (_fallbackEngine is not null)
        {
            await _fallbackEngine.DisposeAsync().ConfigureAwait(false);
            _fallbackEngine = null;
        }
    }
}

/// <summary>
/// Printable wrapper over raster/vector/animated image frames placed on Letter/Landscape pages with a 24pt margin.
/// </summary>
public sealed class ImagePrintableDocument : IPrintableDocument, IDisposable, IAsyncDisposable
{
    private readonly List<SKBitmap> _frames = [];
    private bool _disposed;

    public string DocumentName { get; }
    public int PageCount => _frames.Count;

    public ImagePrintableDocument(string documentName, IEnumerable<SKBitmap> frames)
    {
        DocumentName = documentName;
        foreach (SKBitmap frame in frames)
        {
            SKBitmap copy = frame.Copy();
            if (copy is not null)
            {
                _frames.Add(copy);
            }
        }
    }

    public (double WidthPoints, double HeightPoints) GetPageSizePoints(int zeroBasedPageIndex)
    {
        if (zeroBasedPageIndex < 0 || zeroBasedPageIndex >= _frames.Count)
            return (612, 792);

        SKBitmap frame = _frames[zeroBasedPageIndex];
        return frame.Width > frame.Height ? (792, 612) : (612, 792);
    }

    public Task<SKBitmap> RenderPageForPrintAsync(int zeroBasedPageIndex, int dpi = 300, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (zeroBasedPageIndex < 0 || zeroBasedPageIndex >= _frames.Count)
            throw new ArgumentOutOfRangeException(nameof(zeroBasedPageIndex));

        int clampedDpi = Math.Clamp(dpi, 36, 600);
        (double wPt, double hPt) = GetPageSizePoints(zeroBasedPageIndex);
        int pageW = Math.Max(1, (int)Math.Round(wPt * clampedDpi / 72.0));
        int pageH = Math.Max(1, (int)Math.Round(hPt * clampedDpi / 72.0));
        float margin = (float)(24.0 * clampedDpi / 72.0);

        SKBitmap frame = _frames[zeroBasedPageIndex];
        var result = new SKBitmap(new SKImageInfo(pageW, pageH, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);

        float availW = Math.Max(1f, pageW - (margin * 2f));
        float availH = Math.Max(1f, pageH - (margin * 2f));
        float scale = Math.Min(availW / Math.Max(1f, frame.Width), availH / Math.Max(1f, frame.Height));
        float drawW = frame.Width * scale;
        float drawH = frame.Height * scale;
        float x = (pageW - drawW) / 2f;
        float y = (pageH - drawH) / 2f;

        var dest = SKRect.Create(x, y, drawW, drawH);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawBitmap(frame, dest, paint);
        canvas.Flush();

        return Task.FromResult(result);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (SKBitmap frame in _frames)
        {
            frame.Dispose();
        }
        _frames.Clear();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Printable wrapper over a parsed PPTX presentation rendered via <see cref="PptxSlideRenderer"/>.
/// </summary>
public sealed class PresentationPrintableDocument : IPrintableDocument
{
    private readonly PptxPresentationData _deck;

    public string DocumentName { get; }
    public int PageCount => _deck.Slides.Count;

    public PresentationPrintableDocument(string documentName, PptxPresentationData deck)
    {
        DocumentName = documentName;
        _deck = deck;
    }

    public (double WidthPoints, double HeightPoints) GetPageSizePoints(int zeroBasedPageIndex)
    {
        double wPt = Math.Max(72.0, _deck.SlideWidthPx * 72.0 / 96.0);
        double hPt = Math.Max(72.0, _deck.SlideHeightPx * 72.0 / 96.0);
        return (wPt, hPt);
    }

    public Task<SKBitmap> RenderPageForPrintAsync(int zeroBasedPageIndex, int dpi = 300, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (zeroBasedPageIndex < 0 || zeroBasedPageIndex >= _deck.Slides.Count)
            throw new ArgumentOutOfRangeException(nameof(zeroBasedPageIndex));

        int clampedDpi = Math.Clamp(dpi, 36, 600);
        (double wPt, double hPt) = GetPageSizePoints(zeroBasedPageIndex);
        int widthPx = Math.Clamp((int)Math.Round(wPt * clampedDpi / 72.0), 64, 4096);
        int heightPx = Math.Clamp((int)Math.Round(hPt * clampedDpi / 72.0), 64, 4096);

        SKBitmap rendered = PptxSlideRenderer.RenderSlide(_deck, _deck.Slides[zeroBasedPageIndex], widthPx, heightPx);
        return Task.FromResult(rendered);
    }
}

/// <summary>
/// Printable document backed by a lazily generated private temp PDF exported via PdfFormatExporter.
/// Call DisposeAsync() to close PDFium and remove the temp file cleanly.
/// </summary>
public sealed class PdfExportBackedPrintableDocument : IPrintableDocument, IAsyncDisposable
{
    private readonly Func<string, CancellationToken, Task> _exportPdfAsync;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private string? _tempPdfPath;
    private PdfiumRenderEngine? _engine;
    private IReadOnlyList<PdfPageInfo> _pages = [];
    private bool _disposed;

    public string DocumentName { get; }
    public int PageCount => _pages.Count;

    public PdfExportBackedPrintableDocument(string documentName, Func<string, CancellationToken, Task> exportPdfAsync)
    {
        DocumentName = documentName;
        _exportPdfAsync = exportPdfAsync;
    }

    public async Task EnsureInitializedAsync(CancellationToken ct = default)
    {
        if (_engine is not null || _disposed)
            return;

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_engine is not null || _disposed)
                return;

            string tempDir = Path.Combine(Path.GetTempPath(), "PdfStudio", "Print");
            Directory.CreateDirectory(tempDir);
            string tempPath = Path.Combine(tempDir, $"{Guid.NewGuid():N}.pdf");
            _tempPdfPath = tempPath;

            await _exportPdfAsync(tempPath, ct).ConfigureAwait(false);
            var engine = new PdfiumRenderEngine();
            _pages = await engine.OpenAsync(tempPath, ct: ct).ConfigureAwait(false);
            _engine = engine;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public (double WidthPoints, double HeightPoints) GetPageSizePoints(int zeroBasedPageIndex)
    {
        if (zeroBasedPageIndex < 0 || zeroBasedPageIndex >= _pages.Count)
            return (612, 792);

        PdfPageInfo info = _pages[zeroBasedPageIndex];
        bool swap = ((info.RotationDegrees / 90) % 2) != 0;
        double w = swap ? info.HeightPoints : info.WidthPoints;
        double h = swap ? info.WidthPoints : info.HeightPoints;
        return (Math.Max(72, w), Math.Max(72, h));
    }

    public async Task<SKBitmap> RenderPageForPrintAsync(int zeroBasedPageIndex, int dpi = 300, CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        if (_engine is null || zeroBasedPageIndex < 0 || zeroBasedPageIndex >= _pages.Count)
            throw new ArgumentOutOfRangeException(nameof(zeroBasedPageIndex));

        int clampedDpi = Math.Clamp(dpi, 36, 600);
        (double wPt, double hPt) = GetPageSizePoints(zeroBasedPageIndex);
        int targetW = Math.Max(1, (int)Math.Round(wPt * clampedDpi / 72.0));
        int targetH = Math.Max(1, (int)Math.Round(hPt * clampedDpi / 72.0));

        var request = new RenderRequest(
            zeroBasedPageIndex,
            targetW,
            targetH,
            RotationQuarterTurns: 0,
            Priority: RenderPriority.VisibleViewport,
            CancellationToken: ct);

        return await _engine.RenderPageAsync(request).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (_engine is not null)
        {
            await _engine.DisposeAsync().ConfigureAwait(false);
            _engine = null;
        }

        if (!string.IsNullOrWhiteSpace(_tempPdfPath))
        {
            try
            {
                if (File.Exists(_tempPdfPath))
                    File.Delete(_tempPdfPath);
            }
            catch
            {
                // Ignore transient file lock cleanup failures on temp print artifacts.
            }
            _tempPdfPath = null;
        }

        _initLock.Dispose();
    }
}
