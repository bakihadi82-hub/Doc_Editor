using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Formats.Pptx;
using PdfStudio.Editing.PdfSharp;
using SkiaSharp;

namespace PdfStudio.App.ViewModels;

public sealed partial class PresentationSlideItemViewModel : ObservableObject
{
    public int SlideIndex { get; }
    public int SlideNumber => SlideIndex + 1;
    public string Title { get; }
    public Bitmap? Thumbnail { get; set; }

    [ObservableProperty] private bool _isActive;

    public PresentationSlideItemViewModel(int slideIndex, string title, Bitmap? thumbnail)
    {
        SlideIndex = slideIndex;
        Title = title;
        Thumbnail = thumbnail;
    }
}

public sealed partial class PresentationWorkspaceViewModel : DocumentTabViewModel
{
    private PptxPresentationData? _deck;
    private readonly List<int> _searchMatches = [];
    private int _activeMatchIndex = -1;

    public ObservableCollection<PresentationSlideItemViewModel> Slides { get; } = [];

    [ObservableProperty] private int _currentSlideIndex;
    [ObservableProperty] private Bitmap? _activeSlideBitmap;
    [ObservableProperty] private string _speakerNotes = string.Empty;
    [ObservableProperty] private bool _showNotes = true;
    [ObservableProperty] private int _zoomPercent = 100;
    [ObservableProperty] private string _findQuery = string.Empty;
    [ObservableProperty] private string _searchStatusLabel = "0 of 0";

    public PptxPresentationData? Deck => _deck;
    public IReadOnlyList<int> SearchMatches => _searchMatches;
    public int SlideCount => Slides.Count;
    public int CurrentSlideNumber => Slides.Count == 0 ? 0 : CurrentSlideIndex + 1;
    public string SlideCounterText => Slides.Count == 0 ? "No slides" : $"Slide {CurrentSlideNumber} of {SlideCount}";

    public override bool CanUndo => false;
    public override bool CanRedo => false;

    public override WorkspaceCapabilities Capabilities =>
        WorkspaceCapabilities.HasPages |
        WorkspaceCapabilities.CanExportPdf |
        WorkspaceCapabilities.CanPrint |
        WorkspaceCapabilities.CanSearch |
        WorkspaceCapabilities.CanZoom;

    public override StatusBarSnapshot StatusSnapshot =>
        new(
            ContextStatusText,
            CurrentPage: CurrentSlideNumber,
            TotalPages: SlideCount,
            FormatLabel: FormatBadgeText,
            ZoomPercent: ZoomPercent,
            SelectionOrPositionLabel: SlideCounterText);

    public override IReadOnlyList<OutlineNode> NavigationOutline =>
        Slides.Select(s => new OutlineNode($"{s.SlideNumber}. {s.Title}", TargetPageIndex: s.SlideIndex, Level: 0)).ToList();

    public override SearchSummary CurrentSearchSummary => new(_searchMatches.Count, _activeMatchIndex);

    public PresentationWorkspaceViewModel(string filePath)
        : base(filePath, DocumentFormatKind.Presentation)
    {
        IsReadOnly = true;
    }

    public override async Task LoadAsync(CancellationToken ct = default)
    {
        var deck = await PptxPresentationService.LoadAsync(OriginalFilePath, ct);
        ApplyDeck(deck);
    }

    public void LoadDeck(PptxPresentationData deck) => ApplyDeck(deck);

    private void ApplyDeck(PptxPresentationData deck)
    {
        DisposeBitmaps();
        Slides.Clear();
        _deck = deck;

        double aspect = Math.Max(0.4, Math.Min(3.0, deck.SlideWidthPx / Math.Max(1.0, deck.SlideHeightPx)));
        int thumbW = 160;
        int thumbH = Math.Max(60, (int)Math.Round(thumbW / aspect));

        for (int i = 0; i < deck.Slides.Count; i++)
        {
            var slide = deck.Slides[i];
            using var skThumb = PptxSlideRenderer.RenderSlide(deck, slide, thumbW, thumbH);
            var avThumb = ToAvaloniaBitmap(skThumb);
            Slides.Add(new PresentationSlideItemViewModel(i, slide.Title, avThumb));
        }

        SelectSlideIndex(0);
        UpdateMetadataBadges();
    }

    [RelayCommand]
    private void SelectSlide(PresentationSlideItemViewModel? item)
    {
        if (item is not null) SelectSlideIndex(item.SlideIndex);
    }

    [RelayCommand]
    private void NextSlide()
    {
        if (Slides.Count == 0) return;
        SelectSlideIndex(Math.Min(Slides.Count - 1, CurrentSlideIndex + 1));
    }

    [RelayCommand]
    private void PreviousSlide()
    {
        if (Slides.Count == 0) return;
        SelectSlideIndex(Math.Max(0, CurrentSlideIndex - 1));
    }

    [RelayCommand]
    private void ToggleNotes() => ShowNotes = !ShowNotes;

    [RelayCommand]
    private void FitSlide() => ZoomPercent = 100;

    public void SelectSlideIndex(int index)
    {
        if (_deck is null || _deck.Slides.Count == 0) return;
        int clamped = Math.Clamp(index, 0, _deck.Slides.Count - 1);
        CurrentSlideIndex = clamped;
        for (int i = 0; i < Slides.Count; i++) Slides[i].IsActive = i == clamped;

        var slide = _deck.Slides[clamped];
        SpeakerNotes = slide.SpeakerNotes;

        int renderW = Math.Clamp((int)Math.Round(_deck.SlideWidthPx * 1.5), 480, 1920);
        int renderH = Math.Clamp((int)Math.Round(_deck.SlideHeightPx * 1.5), 270, 1280);
        using var sk = PptxSlideRenderer.RenderSlide(_deck, slide, renderW, renderH);
        var prev = ActiveSlideBitmap;
        ActiveSlideBitmap = ToAvaloniaBitmap(sk);
        prev?.Dispose();

        OnPropertyChanged(nameof(CurrentSlideNumber));
        OnPropertyChanged(nameof(SlideCounterText));
        UpdateMetadataBadges();
    }

    public double ScaledSlideMaxWidth => 960.0 * (ZoomPercent / 100.0);
    public double ScaledSlideMaxHeight => 580.0 * (ZoomPercent / 100.0);

    partial void OnZoomPercentChanged(int value)
    {
        OnPropertyChanged(nameof(ScaledSlideMaxWidth));
        OnPropertyChanged(nameof(ScaledSlideMaxHeight));
        OnPropertyChanged(nameof(StatusSnapshot));
    }

    public override void ApplyZoom(double zoomPercent)
    {
        ZoomPercent = Math.Clamp((int)Math.Round(zoomPercent), 25, 400);
    }

    public override Task<SearchSummary> FindAsync(SearchQuery query, CancellationToken ct = default)
    {
        FindQuery = query.Query ?? string.Empty;
        _searchMatches.Clear();
        _activeMatchIndex = -1;
        if (_deck is not null && !string.IsNullOrWhiteSpace(FindQuery))
        {
            var effective = query with { UseRegex = false };
            for (int i = 0; i < _deck.Slides.Count; i++)
            {
                if (TextReplaceUtility.FindAllMatches(_deck.Slides[i].ExtractAllText(), effective, out _).Count > 0)
                    _searchMatches.Add(i);
            }
        }
        if (_searchMatches.Count > 0)
        {
            _activeMatchIndex = 0;
            SelectSlideIndex(_searchMatches[0]);
            SearchStatusLabel = $"1 of {_searchMatches.Count}";
        }
        else
        {
            SearchStatusLabel = "0 of 0";
        }
        return Task.FromResult(CurrentSearchSummary);
    }

    public override void NextSearchMatch()
    {
        if (_searchMatches.Count == 0) return;
        _activeMatchIndex = (_activeMatchIndex + 1) % _searchMatches.Count;
        SelectSlideIndex(_searchMatches[_activeMatchIndex]);
        SearchStatusLabel = $"{_activeMatchIndex + 1} of {_searchMatches.Count}";
    }

    public override void PreviousSearchMatch()
    {
        if (_searchMatches.Count == 0) return;
        _activeMatchIndex = (_activeMatchIndex - 1 + _searchMatches.Count) % _searchMatches.Count;
        SelectSlideIndex(_searchMatches[_activeMatchIndex]);
        SearchStatusLabel = $"{_activeMatchIndex + 1} of {_searchMatches.Count}";
    }

    public override void ClearSearch()
    {
        _searchMatches.Clear();
        _activeMatchIndex = -1;
        SearchStatusLabel = "0 of 0";
    }

    public override Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default)
    {
        if (_deck is null)
            return Task.FromResult(new ExportResult(false, targetPath, "No presentation loaded."));
        return DocumentExportService.Default.ExportPresentationAsync(_deck, format, targetPath, CurrentSlideIndex, ct);
    }

    public override IPrintableDocument? GetPrintableDocument()
        => _deck is null || _deck.Slides.Count == 0
            ? null
            : new PdfStudio.App.Services.PresentationPrintableDocument(DisplayName, _deck);

    public void UpdateMetadataBadges()
    {
        MicroMetadataBadge = SlideCount == 1 ? "1 slide" : $"{SlideCount} slides";
        ContextStatusText = $"{SlideCounterText} • {_deck?.SlideWidthPx:0} × {_deck?.SlideHeightPx:0} px";
        OnPropertyChanged(nameof(StatusSnapshot));
        OnPropertyChanged(nameof(NavigationOutline));
    }

    private static Bitmap ToAvaloniaBitmap(SKBitmap sk)
    {
        int width = Math.Max(1, sk.Width);
        int height = Math.Max(1, sk.Height);
        var wb = new WriteableBitmap(
            new Avalonia.PixelSize(width, height),
            new Avalonia.Vector(96, 96),
            Avalonia.Platform.PixelFormat.Bgra8888,
            Avalonia.Platform.AlphaFormat.Premul);
        using (var fb = wb.Lock())
        using (var pixmap = sk.PeekPixels())
        {
            if (pixmap is not null)
            {
                var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
                pixmap.ReadPixels(info, fb.Address, fb.RowBytes, 0, 0);
            }
        }
        return wb;
    }

    private void DisposeBitmaps()
    {
        ActiveSlideBitmap?.Dispose();
        ActiveSlideBitmap = null;
        foreach (var s in Slides)
        {
            s.Thumbnail?.Dispose();
            s.Thumbnail = null;
        }
    }

    public override ValueTask DisposeAsync()
    {
        DisposeBitmaps();
        return base.DisposeAsync();
    }
}
