using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Formats;
using PdfStudio.Editing.PdfSharp;
using SkiaSharp;

namespace PdfStudio.App.ViewModels;

public sealed partial class ImageWorkspaceViewModel : DocumentTabViewModel
{
    private const int MaxUndoSnapshots = 20;
    private readonly List<SKBitmap> _undoStack = [];
    private readonly List<SKBitmap> _redoStack = [];
    private readonly List<SKBitmap> _frames = [];
    private readonly List<int> _frameDelaysMs = [];
    private Avalonia.Threading.DispatcherTimer? _animTimer;
    private bool _suppressAspectSync;

    public SKBitmap? CurrentBitmap { get; private set; }

    [ObservableProperty] private int _currentFrameIndex;
    [ObservableProperty] private int _frameCount = 1;
    [ObservableProperty] private bool _isAnimatedGif;
    [ObservableProperty] private bool _isMultiPageTiff;
    [ObservableProperty] private bool _isVectorSvg;
    [ObservableProperty] private bool _isAnimationPlaying;

    public bool HasMultipleFrames => FrameCount > 1;
    public string FrameCounterText => IsMultiPageTiff
        ? $"Page {CurrentFrameIndex + 1} / {FrameCount}"
        : $"Frame {CurrentFrameIndex + 1} / {FrameCount}";

    [ObservableProperty]
    private int _imageWidth;

    [ObservableProperty]
    private int _imageHeight;

    [ObservableProperty]
    private int _zoomPercent = 100;

    [ObservableProperty]
    private bool _isCropping;

    [ObservableProperty]
    private int _cropX;

    [ObservableProperty]
    private int _cropY;

    [ObservableProperty]
    private int _cropWidth;

    [ObservableProperty]
    private int _cropHeight;

    [ObservableProperty]
    private bool _isResizePanelOpen;

    [ObservableProperty]
    private int _resizeWidth = 800;

    [ObservableProperty]
    private int _resizeHeight = 600;

    [ObservableProperty]
    private bool _lockAspectRatio = true;

    public override bool CanUndo => _undoStack.Count > 0;
    public override bool CanRedo => _redoStack.Count > 0;

    public override WorkspaceCapabilities Capabilities =>
        WorkspaceCapabilities.HasImageTools |
        WorkspaceCapabilities.CanExportPdf |
        WorkspaceCapabilities.CanPrint |
        WorkspaceCapabilities.CanZoom;

    public override StatusBarSnapshot StatusSnapshot =>
        new(
            ContextStatusText,
            FormatLabel: FormatBadgeText,
            ZoomPercent: ZoomPercent,
            SelectionOrPositionLabel: HasMultipleFrames ? $"{ImageWidth} × {ImageHeight} px • {FrameCounterText}" : $"{ImageWidth} × {ImageHeight} px");

    public event Action? RequestInvalidateCanvas;
    public event Action? RequestFitToScreen;

    public ImageWorkspaceViewModel(string filePath)
        : base(filePath, DocumentFormatKind.Image)
    {
    }

    public override async Task LoadAsync(CancellationToken ct = default)
    {
        var doc = await ImageDocumentService.LoadDocumentAsync(OriginalFilePath, ct);
        StopAnimation();
        DisposeFrames();
        IsAnimatedGif = doc.IsAnimatedGif;
        IsMultiPageTiff = doc.IsMultiPageTiff;
        IsVectorSvg = doc.IsVectorSvg;
        _frames.AddRange(doc.Frames);
        _frameDelaysMs.AddRange(doc.FrameDelaysMs);
        doc.Frames.Clear();

        FrameCount = Math.Max(1, _frames.Count);
        CurrentFrameIndex = 0;
        OnPropertyChanged(nameof(HasMultipleFrames));
        OnPropertyChanged(nameof(FrameCounterText));

        if (_frames.Count > 0)
            SetBitmap(ImageDocumentService.CloneBitmap(_frames[0]), resetHistory: true);
    }

    public void LoadBitmap(SKBitmap bitmap)
    {
        StopAnimation();
        DisposeFrames();
        IsAnimatedGif = false;
        IsMultiPageTiff = false;
        IsVectorSvg = false;
        FrameCount = 1;
        CurrentFrameIndex = 0;
        OnPropertyChanged(nameof(HasMultipleFrames));
        OnPropertyChanged(nameof(FrameCounterText));
        SetBitmap(ImageDocumentService.CloneBitmap(bitmap), resetHistory: true);
    }

    [RelayCommand]
    private void NextFrame()
    {
        if (_frames.Count <= 1) return;
        SelectFrame((CurrentFrameIndex + 1) % _frames.Count);
    }

    [RelayCommand]
    private void PreviousFrame()
    {
        if (_frames.Count <= 1) return;
        SelectFrame((CurrentFrameIndex - 1 + _frames.Count) % _frames.Count);
    }

    [RelayCommand]
    private void ToggleAnimationPlayback()
    {
        if (!IsAnimatedGif || _frames.Count <= 1) return;
        if (IsAnimationPlaying) { StopAnimation(); return; }

        int delay = _frameDelaysMs.Count > CurrentFrameIndex && _frameDelaysMs[CurrentFrameIndex] > 0
            ? Math.Max(20, _frameDelaysMs[CurrentFrameIndex])
            : 100;
        _animTimer ??= new Avalonia.Threading.DispatcherTimer();
        _animTimer.Interval = TimeSpan.FromMilliseconds(delay);
        _animTimer.Tick -= OnAnimationTick;
        _animTimer.Tick += OnAnimationTick;
        _animTimer.Start();
        IsAnimationPlaying = true;
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        if (_frames.Count <= 1) { StopAnimation(); return; }
        SelectFrame((CurrentFrameIndex + 1) % _frames.Count);
        if (_animTimer is not null && CurrentFrameIndex < _frameDelaysMs.Count && _frameDelaysMs[CurrentFrameIndex] > 0)
            _animTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, _frameDelaysMs[CurrentFrameIndex]));
    }

    private void StopAnimation()
    {
        if (_animTimer is not null)
        {
            _animTimer.Stop();
            _animTimer.Tick -= OnAnimationTick;
        }
        IsAnimationPlaying = false;
    }

    public void SelectFrame(int index)
    {
        if (_frames.Count == 0) return;
        CurrentFrameIndex = Math.Clamp(index, 0, _frames.Count - 1);
        SetBitmap(ImageDocumentService.CloneBitmap(_frames[CurrentFrameIndex]), resetHistory: true);
        OnPropertyChanged(nameof(FrameCounterText));
    }

    private void DisposeFrames()
    {
        foreach (var f in _frames) f.Dispose();
        _frames.Clear();
        _frameDelaysMs.Clear();
    }

    private void SetBitmap(SKBitmap bitmap, bool resetHistory)
    {
        if (resetHistory)
        {
            ClearHistory();
            CurrentBitmap?.Dispose();
        }

        CurrentBitmap = bitmap;
        ImageWidth = bitmap.Width;
        ImageHeight = bitmap.Height;
        ResizeWidth = bitmap.Width;
        ResizeHeight = bitmap.Height;
        ResetCropRegion();
        UpdateMetadataBadges();
        RequestInvalidateCanvas?.Invoke();
    }

    partial void OnZoomPercentChanged(int value)
    {
        UpdateMetadataBadges();
        RequestInvalidateCanvas?.Invoke();
    }

    partial void OnResizeWidthChanged(int value)
    {
        if (_suppressAspectSync || !LockAspectRatio || ImageWidth <= 0 || value <= 0) return;
        _suppressAspectSync = true;
        ResizeHeight = Math.Max(1, (int)Math.Round(value * (ImageHeight / (double)ImageWidth)));
        _suppressAspectSync = false;
    }

    partial void OnResizeHeightChanged(int value)
    {
        if (_suppressAspectSync || !LockAspectRatio || ImageHeight <= 0 || value <= 0) return;
        _suppressAspectSync = true;
        ResizeWidth = Math.Max(1, (int)Math.Round(value * (ImageWidth / (double)ImageHeight)));
        _suppressAspectSync = false;
    }

    private void PushUndoAndReplace(SKBitmap nextBitmap)
    {
        if (CurrentBitmap is not null)
        {
            _undoStack.Add(CurrentBitmap);
            if (_undoStack.Count > MaxUndoSnapshots)
            {
                _undoStack[0].Dispose();
                _undoStack.RemoveAt(0);
            }
        }
        foreach (var r in _redoStack) r.Dispose();
        _redoStack.Clear();

        SetBitmap(nextBitmap, resetHistory: false);
        IsDirty = true;
        NotifyUndoRedo();
    }

    [RelayCommand]
    private void Rotate90Cw()
    {
        if (CurrentBitmap is null) return;
        PushUndoAndReplace(ImageDocumentService.Rotate90Cw(CurrentBitmap));
    }

    [RelayCommand]
    private void Rotate90Ccw()
    {
        if (CurrentBitmap is null) return;
        PushUndoAndReplace(ImageDocumentService.Rotate90Ccw(CurrentBitmap));
    }

    [RelayCommand]
    private void FlipHorizontal()
    {
        if (CurrentBitmap is null) return;
        PushUndoAndReplace(ImageDocumentService.FlipHorizontal(CurrentBitmap));
    }

    [RelayCommand]
    private void FlipVertical()
    {
        if (CurrentBitmap is null) return;
        PushUndoAndReplace(ImageDocumentService.FlipVertical(CurrentBitmap));
    }

    [RelayCommand]
    private void ToggleCropMode()
    {
        IsCropping = !IsCropping;
        if (IsCropping)
        {
            ResetCropRegion();
        }
        RequestInvalidateCanvas?.Invoke();
    }

    public void SetCropRegion(int x, int y, int width, int height)
    {
        if (CurrentBitmap is null) return;
        CropX = Math.Clamp(x, 0, Math.Max(0, ImageWidth - 1));
        CropY = Math.Clamp(y, 0, Math.Max(0, ImageHeight - 1));
        CropWidth = Math.Clamp(width, 1, Math.Max(1, ImageWidth - CropX));
        CropHeight = Math.Clamp(height, 1, Math.Max(1, ImageHeight - CropY));
        RequestInvalidateCanvas?.Invoke();
    }

    private void ResetCropRegion()
    {
        if (ImageWidth <= 0 || ImageHeight <= 0) return;
        int insetX = Math.Max(0, ImageWidth / 10);
        int insetY = Math.Max(0, ImageHeight / 10);
        CropX = insetX;
        CropY = insetY;
        CropWidth = Math.Max(1, ImageWidth - insetX * 2);
        CropHeight = Math.Max(1, ImageHeight - insetY * 2);
    }

    [RelayCommand]
    private void ApplyCrop()
    {
        if (CurrentBitmap is null) return;
        var rect = new SKRectI(CropX, CropY, CropX + CropWidth, CropY + CropHeight);
        PushUndoAndReplace(ImageDocumentService.Crop(CurrentBitmap, rect));
        IsCropping = false;
    }

    [RelayCommand]
    private void CancelCrop()
    {
        IsCropping = false;
        RequestInvalidateCanvas?.Invoke();
    }

    [RelayCommand]
    private void OpenResizePanel()
    {
        ResizeWidth = ImageWidth;
        ResizeHeight = ImageHeight;
        IsResizePanelOpen = true;
    }

    [RelayCommand]
    private void ApplyResize()
    {
        if (CurrentBitmap is null) return;
        IsResizePanelOpen = false;
        if (ResizeWidth == ImageWidth && ResizeHeight == ImageHeight) return;
        PushUndoAndReplace(ImageDocumentService.Resize(CurrentBitmap, ResizeWidth, ResizeHeight));
    }

    [RelayCommand]
    private void CancelResize() => IsResizePanelOpen = false;

    [RelayCommand]
    private void ZoomIn() => ZoomPercent = Math.Clamp((int)Math.Round(ZoomPercent * 1.25), 10, 800);

    [RelayCommand]
    private void ZoomOut() => ZoomPercent = Math.Clamp((int)Math.Round(ZoomPercent / 1.25), 10, 800);

    [RelayCommand]
    private void ResetZoom() => ZoomPercent = 100;

    [RelayCommand]
    private void FitToScreen() => RequestFitToScreen?.Invoke();

    public override void ApplyZoom(double zoomPercent)
    {
        ZoomPercent = Math.Clamp((int)Math.Round(zoomPercent), 10, 800);
    }

    public override void Undo()
    {
        if (_undoStack.Count == 0 || CurrentBitmap is null) return;
        _redoStack.Add(CurrentBitmap);
        var prev = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        SetBitmap(prev, resetHistory: false);
        IsDirty = _undoStack.Count > 0;
        NotifyUndoRedo();
    }

    public override void Redo()
    {
        if (_redoStack.Count == 0 || CurrentBitmap is null) return;
        _undoStack.Add(CurrentBitmap);
        var next = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        SetBitmap(next, resetHistory: false);
        IsDirty = true;
        NotifyUndoRedo();
    }

    public override async Task SaveAsync(string? targetPath = null, CancellationToken ct = default)
    {
        if (CurrentBitmap is null) return;
        string resolved = string.IsNullOrWhiteSpace(targetPath) ? OriginalFilePath : targetPath;
        await ImageDocumentService.SaveAtomicAsync(resolved, CurrentBitmap, ct);
        OriginalFilePath = resolved;
        WorkingFilePath = resolved;
        ClearHistory();
        IsDirty = false;
        NotifyUndoRedo();
        RefreshFileMetadata();
        UpdateMetadataBadges();
    }

    public override Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default)
    {
        if (CurrentBitmap is null)
            return Task.FromResult(new ExportResult(false, targetPath, "No image loaded."));

        IReadOnlyList<SKBitmap> framesToExport = format == ExportFormat.Pdf && _frames.Count > 1
            ? _frames
            : [CurrentBitmap];
        return DocumentExportService.Default.ExportImagesAsync(framesToExport, format, targetPath, ct);
    }

    public async Task ExportToPdfAsync(string targetPdfPath, CancellationToken ct = default)
    {
        if (CurrentBitmap is null) return;
        IReadOnlyList<SKBitmap> framesToExport = _frames.Count > 1 ? _frames : [CurrentBitmap];
        await PdfFormatExporter.ExportImagesAsync(framesToExport, targetPdfPath, ct);
    }

    public override IPrintableDocument? GetPrintableDocument()
    {
        if (CurrentBitmap is null) return null;
        IReadOnlyList<SKBitmap> framesToPrint = _frames.Count > 1 ? _frames : [CurrentBitmap];
        return new PdfStudio.App.Services.ImagePrintableDocument(DisplayName, framesToPrint);
    }

    public override DocumentTabViewModel? CreateDuplicate(string copyPath, Func<string, string>? createTempFilePath = null)
    {
        if (CurrentBitmap is null) return null;
        var copy = new ImageWorkspaceViewModel(copyPath) { IsLoaded = true };
        copy.LoadBitmap(CurrentBitmap);
        copy.IsDirty = true;
        return copy;
    }

    public void UpdateMetadataBadges()
    {
        MicroMetadataBadge = HasMultipleFrames ? $"{FrameCount}F" : $"{ImageWidth}×{ImageHeight}";
        ContextStatusText = HasMultipleFrames
            ? $"{ImageWidth} × {ImageHeight} px • {FrameCounterText} • {FormatBadgeText} • {ZoomPercent}%"
            : $"{ImageWidth} × {ImageHeight} px • {FormatBadgeText} • {ZoomPercent}%";
        OnPropertyChanged(nameof(StatusSnapshot));
    }

    private void NotifyUndoRedo()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    private void ClearHistory()
    {
        foreach (var b in _undoStack) b.Dispose();
        _undoStack.Clear();
        foreach (var b in _redoStack) b.Dispose();
        _redoStack.Clear();
    }

    public override ValueTask DisposeAsync()
    {
        StopAnimation();
        _animTimer = null;
        ClearHistory();
        DisposeFrames();
        CurrentBitmap?.Dispose();
        CurrentBitmap = null;
        return ValueTask.CompletedTask;
    }
}
