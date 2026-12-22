using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.App.Services;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Printing;
using SkiaSharp;

namespace PdfStudio.App.ViewModels;

public sealed partial class PrintPreviewViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IPrintService _printService;
    private IPrintableDocument? _activeDocument;
    private CancellationTokenSource? _renderCts;
    private int _currentDocPageOneBased = 1;

    public ObservableCollection<string> InstalledPrinters { get; } = [];
    public IReadOnlyList<string> PageRangeModes { get; } = ["All Pages", "Current Page", "Custom Range"];
    public IReadOnlyList<string> OrientationOptions { get; } = ["Auto", "Portrait", "Landscape"];

    [ObservableProperty] private string _selectedPrinter = string.Empty;
    [ObservableProperty] private string _pageRangeMode = "All Pages";
    [ObservableProperty] private string _customPageRange = string.Empty;
    [ObservableProperty] private int _copies = 1;
    [ObservableProperty] private string _orientation = "Auto";
    [ObservableProperty] private bool _fitToPage = true;
    [ObservableProperty] private Bitmap? _previewBitmap;
    [ObservableProperty] private int _previewPageIndex;
    [ObservableProperty] private int _totalPages;
    [ObservableProperty] private string _documentName = string.Empty;
    [ObservableProperty] private string _pageRangeError = string.Empty;
    [ObservableProperty] private bool _isPrinting;
    [ObservableProperty] private bool _isRenderingPreview;
    [ObservableProperty] private string _printStatusMessage = string.Empty;
    [ObservableProperty] private string _previewDimensionsLabel = string.Empty;

    public bool IsCustomRangeMode => string.Equals(PageRangeMode, "Custom Range", StringComparison.Ordinal);
    public bool HasPageRangeError => !string.IsNullOrWhiteSpace(PageRangeError);
    public bool HasPrinters => InstalledPrinters.Count > 0;
    public bool HasPreview => PreviewBitmap is not null;
    public string PreviewPageLabel => TotalPages <= 0 ? "Page 0 of 0" : $"Page {PreviewPageIndex + 1} of {TotalPages}";
    public bool CanPreviousPage => PreviewPageIndex > 0;
    public bool CanNextPage => PreviewPageIndex + 1 < TotalPages;
    public bool CanPrint => _activeDocument is not null && TotalPages > 0 && !HasPageRangeError && !IsPrinting;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(PrintStatusMessage);
    public string EffectiveRangeSpec => PageRangeMode switch
    {
        "Current Page" => "Current",
        "Custom Range" => CustomPageRange,
        _ => "All"
    };

    public PrintPreviewViewModel(IPrintService printService)
    {
        _printService = printService;
        RefreshPrinters();
    }

    partial void OnPageRangeModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsCustomRangeMode));
        ValidateRange();
        OnPropertyChanged(nameof(CanPrint));
    }

    partial void OnCustomPageRangeChanged(string value)
    {
        ValidateRange();
        OnPropertyChanged(nameof(CanPrint));
    }

    public decimal? CopiesValue
    {
        get => Copies;
        set
        {
            int next = value.HasValue ? Math.Clamp((int)decimal.Round(value.Value), 1, 999) : 1;
            if (Copies != next) Copies = next;
        }
    }

    partial void OnCopiesChanged(int value)
    {
        int clamped = Math.Clamp(value, 1, 999);
        if (clamped != value)
        {
            Copies = clamped;
            return;
        }
        OnPropertyChanged(nameof(CopiesValue));
    }

    partial void OnPreviewPageIndexChanged(int value)
    {
        OnPropertyChanged(nameof(PreviewPageLabel));
        OnPropertyChanged(nameof(CanPreviousPage));
        OnPropertyChanged(nameof(CanNextPage));
    }

    partial void OnTotalPagesChanged(int value)
    {
        OnPropertyChanged(nameof(PreviewPageLabel));
        OnPropertyChanged(nameof(CanPreviousPage));
        OnPropertyChanged(nameof(CanNextPage));
        OnPropertyChanged(nameof(CanPrint));
    }

    partial void OnPageRangeErrorChanged(string value)
    {
        OnPropertyChanged(nameof(HasPageRangeError));
        OnPropertyChanged(nameof(CanPrint));
    }

    partial void OnIsPrintingChanged(bool value) => OnPropertyChanged(nameof(CanPrint));

    partial void OnPrintStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatusMessage));

    partial void OnPreviewBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasPreview));

    [RelayCommand]
    public void RefreshPrinters()
    {
        string previous = SelectedPrinter;
        InstalledPrinters.Clear();

        IReadOnlyList<string> found = _printService.GetInstalledPrinters();
        foreach (string p in found)
        {
            InstalledPrinters.Add(p);
        }

        string defaultPrinter = _printService.GetDefaultPrinterName();
        if (!string.IsNullOrWhiteSpace(previous) && InstalledPrinters.Contains(previous))
        {
            SelectedPrinter = previous;
        }
        else if (!string.IsNullOrWhiteSpace(defaultPrinter) && InstalledPrinters.Contains(defaultPrinter))
        {
            SelectedPrinter = defaultPrinter;
        }
        else
        {
            SelectedPrinter = InstalledPrinters.FirstOrDefault() ?? string.Empty;
        }

        OnPropertyChanged(nameof(HasPrinters));
    }

    public async Task LoadForWorkspaceAsync(IDocumentWorkspace? workspace, int currentPageOneBased = 1, CancellationToken ct = default)
    {
        CancelPendingRender();
        await DisposeActiveDocumentAsync();
        ClearPreviewBitmap();

        PrintStatusMessage = string.Empty;
        PreviewDimensionsLabel = string.Empty;
        _currentDocPageOneBased = Math.Max(1, currentPageOneBased);

        if (workspace is null)
        {
            DocumentName = string.Empty;
            TotalPages = 0;
            PreviewPageIndex = 0;
            PageRangeError = string.Empty;
            return;
        }

        RefreshPrinters();
        DocumentName = workspace.DisplayName;
        _activeDocument = workspace.GetPrintableDocument();
        if (_activeDocument is null)
        {
            TotalPages = 0;
            PreviewPageIndex = 0;
            PrintStatusMessage = "This document has no printable pages.";
            OnPropertyChanged(nameof(CanPrint));
            return;
        }

        try
        {
            if (_activeDocument is PdfExportBackedPrintableDocument exportBacked)
            {
                IsRenderingPreview = true;
                await exportBacked.EnsureInitializedAsync(ct);
            }

            TotalPages = Math.Max(0, _activeDocument.PageCount);
            PreviewPageIndex = TotalPages > 0 ? Math.Clamp(_currentDocPageOneBased - 1, 0, TotalPages - 1) : 0;
            ValidateRange();
            OnPropertyChanged(nameof(CanPrint));

            if (TotalPages > 0)
            {
                await RenderCurrentPreviewPageAsync(ct);
            }
            else
            {
                PrintStatusMessage = "This document has no printable pages.";
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by another navigation/document switch.
        }
        catch (Exception ex)
        {
            PrintStatusMessage = $"Could not prepare print preview: {ex.Message}";
        }
        finally
        {
            IsRenderingPreview = false;
        }
    }

    [RelayCommand]
    private async Task PreviousPreviewPageAsync()
    {
        if (!CanPreviousPage) return;
        PreviewPageIndex--;
        await RenderCurrentPreviewPageAsync();
    }

    [RelayCommand]
    private async Task NextPreviewPageAsync()
    {
        if (!CanNextPage) return;
        PreviewPageIndex++;
        await RenderCurrentPreviewPageAsync();
    }

    [RelayCommand]
    private async Task ExecutePrintAsync()
    {
        if (_activeDocument is null || IsPrinting)
            return;

        ValidateRange();
        if (HasPageRangeError)
            return;

        IsPrinting = true;
        PrintStatusMessage = "Sending job to printer…";
        try
        {
            PrintOrientation orientation = Orientation switch
            {
                "Portrait" => PrintOrientation.Portrait,
                "Landscape" => PrintOrientation.Landscape,
                _ => PrintOrientation.Auto
            };

            var settings = new PrintSettings(
                PrinterName: SelectedPrinter,
                PageRangeSpec: EffectiveRangeSpec,
                CurrentPageOneBased: _currentDocPageOneBased,
                Copies: Math.Clamp(Copies, 1, 999),
                Orientation: orientation,
                FitToPage: FitToPage,
                Dpi: 300);

            var progress = new Progress<(int Current, int Total)>(p =>
            {
                PrintStatusMessage = $"Printing page {p.Current} of {p.Total}…";
            });

            PrintResult result = await _printService.PrintAsync(_activeDocument, settings, progress);
            PrintStatusMessage = result.Message;
        }
        catch (Exception ex)
        {
            PrintStatusMessage = $"Printing failed: {ex.Message}";
        }
        finally
        {
            IsPrinting = false;
        }
    }

    private void ValidateRange()
    {
        if (TotalPages <= 0)
        {
            PageRangeError = string.Empty;
            return;
        }

        if (PageRangeParser.TryParseZeroBasedPages(EffectiveRangeSpec, TotalPages, _currentDocPageOneBased, out _, out string? error))
        {
            PageRangeError = string.Empty;
        }
        else
        {
            PageRangeError = error ?? "Invalid page range.";
        }
    }

    private async Task RenderCurrentPreviewPageAsync(CancellationToken externalCt = default)
    {
        if (_activeDocument is null || TotalPages <= 0)
            return;

        CancelPendingRender();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _renderCts = cts;

        IsRenderingPreview = true;
        try
        {
            int pageIdx = Math.Clamp(PreviewPageIndex, 0, TotalPages - 1);
            (double wPt, double hPt) = _activeDocument.GetPageSizePoints(pageIdx);
            PreviewDimensionsLabel = $"{wPt / 72.0:0.0} × {hPt / 72.0:0.0} in";

            using SKBitmap sk = await _activeDocument.RenderPageForPrintAsync(pageIdx, dpi: 110, cts.Token);
            if (cts.IsCancellationRequested)
                return;

            byte[] png = ImageDocumentService.EncodeBytes(sk, ".png");
            using var ms = new MemoryStream(png, writable: false);
            var bitmap = new Bitmap(ms);

            Bitmap? old = PreviewBitmap;
            PreviewBitmap = bitmap;
            old?.Dispose();
        }
        catch (OperationCanceledException)
        {
            // Superseded.
        }
        catch (Exception ex)
        {
            PrintStatusMessage = $"Preview failed: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_renderCts, cts))
            {
                _renderCts = null;
                IsRenderingPreview = false;
            }
            cts.Dispose();
        }
    }

    private void CancelPendingRender()
    {
        var cts = _renderCts;
        _renderCts = null;
        if (cts is not null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
        }
    }

    private void ClearPreviewBitmap()
    {
        Bitmap? old = PreviewBitmap;
        PreviewBitmap = null;
        old?.Dispose();
    }

    private async Task DisposeActiveDocumentAsync()
    {
        IPrintableDocument? doc = _activeDocument;
        _activeDocument = null;
        if (doc is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync();
        }
        else if (doc is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancelPendingRender();
        ClearPreviewBitmap();
        await DisposeActiveDocumentAsync();
    }
}
