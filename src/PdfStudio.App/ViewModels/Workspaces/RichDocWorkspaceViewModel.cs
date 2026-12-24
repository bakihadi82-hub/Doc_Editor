using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Formats.Docx;
using PdfStudio.Core.SpellCheck;
using PdfStudio.Editing.PdfSharp;

namespace PdfStudio.App.ViewModels;

public sealed record FlowSearchMatch(int BlockIndex, int StartOffset, int Length, int TableRow = -1, int TableCol = -1);

public sealed partial class RichDocWorkspaceViewModel : DocumentTabViewModel
{
    private readonly FlowTransactionHistory _history = new();
    private readonly SpellCheckService _spellCheck;
    private readonly List<RichDocBlockViewModel> _searchMatches = [];
    private readonly List<FlowSearchMatch> _detailedMatches = [];
    private CancellationTokenSource? _spellCheckCts;
    private bool _suppressMutations;
    private bool _suppressSelectionInvalidate;
    private bool _syncingSearchQuery;
    private RichDocBlockViewModel? _previousSelectedBlock;
    private int _activeMatchIndex = -1;
    private int _cachedWordCount;

    public FlowDocument Document { get; private set; } = FlowDocument.CreateBlank();
    public ObservableCollection<RichDocBlockViewModel> Blocks { get; } = [];

    [ObservableProperty] private RichDocBlockViewModel? _selectedBlock;
    [ObservableProperty] private FlowSelection _selection = FlowSelection.Zero;
    [ObservableProperty] private int _documentVersion;
    [ObservableProperty] private int _zoomPercent = 100;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private bool _showRulers = true;
    [ObservableProperty] private bool _showHeaderFooterBar;
    [ObservableProperty] private string _measurementUnits = "Inches";
    [ObservableProperty] private string _findQuery = string.Empty;
    [ObservableProperty] private string _replaceText = string.Empty;
    [ObservableProperty] private string _searchStatusLabel = "0 of 0";
    [ObservableProperty] private string? _unsupportedElementsWarning;

    public IReadOnlyList<RichDocBlockViewModel> SearchMatches => _searchMatches;
    public IReadOnlyList<FlowSearchMatch> DetailedSearchMatches => _detailedMatches;
    public int ActiveMatchIndex => _activeMatchIndex;
    public bool HasUnsupportedElementsWarning => !string.IsNullOrWhiteSpace(UnsupportedElementsWarning);
    public bool CanConvertLegacyWithLibreOffice =>
        HasUnsupportedElementsWarning &&
        OriginalFilePath.EndsWith(".doc", StringComparison.OrdinalIgnoreCase) &&
        LegacyOle2Detector.FindLibreOfficeExecutable() is not null;

    public event Action? RequestInvalidateCanvas;
    public event Action<Guid>? RequestScrollToBlockId;
    public event Action<FlowPosition>? RequestEnsurePositionVisible;
    public event Action<int>? RequestScrollToPage;
    public event Func<string, Task>? RequestOpenConvertedFileAsync;

    public void GoToPage(int oneBasedPage)
    {
        int clamped = Math.Clamp(oneBasedPage, 1, Math.Max(1, TotalPages));
        CurrentPage = clamped;
        RequestScrollToPage?.Invoke(clamped);
    }

    public override bool CanUndo => !IsReadOnly && _history.CanUndo;
    public override bool CanRedo => !IsReadOnly && _history.CanRedo;

    public override WorkspaceCapabilities Capabilities =>
        (IsReadOnly ? WorkspaceCapabilities.None : WorkspaceCapabilities.CanEditText | WorkspaceCapabilities.CanFormatRichText | WorkspaceCapabilities.CanInsertTables | WorkspaceCapabilities.CanInsertImages | WorkspaceCapabilities.CanReplace | WorkspaceCapabilities.HasSpellCheck) |
        WorkspaceCapabilities.CanExportPdf |
        WorkspaceCapabilities.CanPrint |
        WorkspaceCapabilities.HasPages |
        WorkspaceCapabilities.HasRulers |
        WorkspaceCapabilities.CanSearch |
        WorkspaceCapabilities.CanZoom;

    public override StatusBarSnapshot StatusSnapshot =>
        new(
            ContextStatusText,
            CurrentPage: CurrentPage,
            TotalPages: TotalPages,
            WordCount: _cachedWordCount,
            FormatLabel: FormatBadgeText,
            ZoomPercent: ZoomPercent,
            SelectionOrPositionLabel: $"Page {CurrentPage} of {TotalPages}");

    public override IReadOnlyList<OutlineNode> NavigationOutline =>
        Document.Blocks
            .OfType<FlowParagraphBlock>()
            .Select(p => (Block: p, Level: FlowStyleIds.HeadingLevel(p.StyleId)))
            .Where(x => x.Level.HasValue)
            .Select(x => new OutlineNode(x.Block.PlainText, TargetAnchor: x.Block.Id.ToString(), Level: x.Level!.Value))
            .ToList();

    public override SearchSummary CurrentSearchSummary => new(_searchMatches.Count, _activeMatchIndex);

    public RichDocWorkspaceViewModel(string filePath, SpellCheckService? spellCheck = null)
        : base(filePath, DocumentFormatKind.RichDocument)
    {
        _spellCheck = spellCheck ?? new SpellCheckService();
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".epub" or ".doc")
            IsReadOnly = true;
    }

    public override async Task LoadAsync(CancellationToken ct = default)
    {
        var doc = await RichDocService.LoadFlowAsync(OriginalFilePath, ct);
        ApplyDocument(doc, clearHistory: true);
        IsDirty = false;
        UpdateMetadataBadges();
        if (!IsReadOnly) ScheduleSpellCheck();
    }

    public void LoadFromFlowDocument(FlowDocument doc)
    {
        ApplyDocument(doc, clearHistory: true);
        IsDirty = false;
        UpdateMetadataBadges();
        ScheduleSpellCheck();
    }

    public void LoadFromModel(RichDocModel model) => LoadFromFlowDocument(FlowDocumentBridge.ToFlowDocument(model));
    public RichDocModel BuildModel() => FlowDocumentBridge.ToRichDocModel(Document);

    private void ApplyDocument(FlowDocument doc, bool clearHistory)
    {
        _suppressMutations = true;
        try
        {
            Document = doc;
            if (Document.Blocks.Count == 0) Document.Blocks.Add(new FlowParagraphBlock());
            UnsupportedElementsWarning = Document.UnsupportedElementsWarning;
            RebuildBlockAdapters();
            if (clearHistory) _history.Clear();

            var clampedPos = ClampPosition(Selection.Active);
            Selection = new FlowSelection(clampedPos, clampedPos);
            SelectedBlock = clampedPos.BlockIndex < Blocks.Count ? Blocks[clampedPos.BlockIndex] : Blocks[0];
            OnPropertyChanged(nameof(HeaderText));
            OnPropertyChanged(nameof(FooterText));
            OnPropertyChanged(nameof(ShowPageNumbers));
            NotifyFormattingFlags();
            NotifyPageSetupFlags();
            NotifyUndoRedo();
            BumpDocumentVersion();
        }
        finally
        {
            _suppressMutations = false;
        }
    }

    private void RebuildBlockAdapters()
    {
        _previousSelectedBlock = null;
        Blocks.Clear();
        foreach (var fb in Document.Blocks)
        {
            Blocks.Add(new RichDocBlockViewModel(fb, OnAdapterMutated));
        }
        RenumberLists();
    }

    private void OnAdapterMutated()
    {
        if (_suppressMutations) return;
        IsDirty = true;
        UpdateMetadataBadges();
        BumpDocumentVersion();
        ScheduleSpellCheck();
    }

    partial void OnUnsupportedElementsWarningChanged(string? value)
    {
        OnPropertyChanged(nameof(HasUnsupportedElementsWarning));
        OnPropertyChanged(nameof(CanConvertLegacyWithLibreOffice));
    }

    [RelayCommand]
    private async Task ConvertLegacyWithLibreOfficeAsync()
    {
        try
        {
            string converted = await LegacyOle2Detector.ConvertWithLibreOfficeAsync(OriginalFilePath, ".docx");
            if (RequestOpenConvertedFileAsync is not null)
                await RequestOpenConvertedFileAsync.Invoke(converted);
        }
        catch (Exception ex)
        {
            UnsupportedElementsWarning = $"LibreOffice conversion failed: {ex.Message}";
        }
    }

    partial void OnCurrentPageChanged(int value) => OnPropertyChanged(nameof(StatusSnapshot));
    partial void OnTotalPagesChanged(int value) => OnPropertyChanged(nameof(StatusSnapshot));

    partial void OnZoomPercentChanged(int value)
    {
        int clamped = Math.Clamp(value, 25, 400);
        if (clamped != value) { ZoomPercent = clamped; return; }
        OnPropertyChanged(nameof(StatusSnapshot));
        RequestInvalidateCanvas?.Invoke();
    }

    partial void OnSelectionChanged(FlowSelection value)
    {
        int idx = Math.Clamp(value.Active.BlockIndex, 0, Math.Max(0, Blocks.Count - 1));
        if (idx < Blocks.Count && !ReferenceEquals(SelectedBlock, Blocks[idx]))
        {
            SelectedBlock = Blocks[idx];
        }
        if (!_suppressSelectionInvalidate)
        {
            NotifyFormattingFlags();
            RequestInvalidateCanvas?.Invoke();
        }
    }

    partial void OnSelectedBlockChanged(RichDocBlockViewModel? value)
    {
        if (_previousSelectedBlock is not null) _previousSelectedBlock.IsSelected = false;
        if (value is not null) value.IsSelected = true;
        _previousSelectedBlock = value;
        if (!_suppressSelectionInvalidate)
        {
            NotifyFormattingFlags();
        }
    }

    public override void ApplyZoom(double zoomPercent) =>
        ZoomPercent = Math.Clamp((int)Math.Round(zoomPercent), 25, 400);

    [RelayCommand] private void DismissUnsupportedWarning() => UnsupportedElementsWarning = null;
    [RelayCommand] private void ToggleRulers() => ShowRulers = !ShowRulers;
    [RelayCommand] private void ToggleHeaderFooterBar() => ShowHeaderFooterBar = !ShowHeaderFooterBar;

    [RelayCommand]
    private void SelectBlock(RichDocBlockViewModel? block)
    {
        if (block is null) return;
        SelectedBlock = block;
        int idx = Blocks.IndexOf(block);
        if (idx >= 0)
        {
            var pos = block.BackingBlock is FlowTableBlock
                ? new FlowPosition(idx, 0, 0, 0)
                : new FlowPosition(idx, 0);
            Selection = new FlowSelection(pos, pos);
            RequestScrollToBlockId?.Invoke(block.Id);
        }
    }

    public void UpdatePageCounts(int currentPage, int totalPages)
    {
        int nextTotal = Math.Max(1, totalPages);
        int nextCur = Math.Clamp(currentPage, 1, nextTotal);
        if (TotalPages != nextTotal) TotalPages = nextTotal;
        if (CurrentPage != nextCur) CurrentPage = nextCur;
    }

    public void SetSelectionFromCanvas(FlowSelection next)
    {
        Selection = new FlowSelection(ClampPosition(next.Anchor), ClampPosition(next.Active));
    }

    public void BumpDocumentVersion()
    {
        DocumentVersion++;
        RequestInvalidateCanvas?.Invoke();
    }

    public override void Undo()
    {
        if (IsReadOnly) return;
        var entry = _history.Undo(Document, Selection);
        if (entry is null) return;
        ApplyDocument(entry.Snapshot, clearHistory: false);
        Selection = new FlowSelection(ClampPosition(entry.Selection.Anchor), ClampPosition(entry.Selection.Active));
        IsDirty = _history.CanUndo;
        NotifyUndoRedo();
        UpdateMetadataBadges();
        ScheduleSpellCheck();
    }

    public override void Redo()
    {
        if (IsReadOnly) return;
        var entry = _history.Redo(Document, Selection);
        if (entry is null) return;
        ApplyDocument(entry.Snapshot, clearHistory: false);
        Selection = new FlowSelection(ClampPosition(entry.Selection.Anchor), ClampPosition(entry.Selection.Active));
        IsDirty = true;
        NotifyUndoRedo();
        UpdateMetadataBadges();
        ScheduleSpellCheck();
    }

    public override async Task SaveAsync(string? targetPath = null, CancellationToken ct = default)
    {
        string resolved = string.IsNullOrWhiteSpace(targetPath) ? OriginalFilePath : targetPath;
        var snapshot = Document.Clone(includeBaselines: true);
        await RichDocService.SaveFlowAtomicAsync(resolved, snapshot, ct);
        Document.SyncBaselinesFrom(snapshot);
        OriginalFilePath = resolved;
        WorkingFilePath = resolved;
        _history.Clear();
        IsDirty = false;
        NotifyUndoRedo();
        RefreshFileMetadata();
        UpdateMetadataBadges();
    }

    public override Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default)
        => DocumentExportService.Default.ExportFlowDocumentAsync(Document, format, targetPath, ct);

    public Task ExportToPdfAsync(string targetPdfPath, CancellationToken ct = default) =>
        PdfFormatExporter.ExportFlowDocumentAsync(Document, targetPdfPath, ct);

    public override IPrintableDocument? GetPrintableDocument()
    {
        var snapshot = Document.Clone(includeBaselines: true);
        return new PdfStudio.App.Services.PdfExportBackedPrintableDocument(
            DisplayName,
            (path, ct) => PdfFormatExporter.ExportFlowDocumentAsync(snapshot, path, ct));
    }

    public override DocumentTabViewModel? CreateDuplicate(string copyPath, Func<string, string>? createTempFilePath = null)
    {
        var copy = new RichDocWorkspaceViewModel(copyPath, _spellCheck) { IsLoaded = true };
        copy.LoadFromFlowDocument(Document.Clone(includeBaselines: true));
        copy.IsDirty = true;
        return copy;
    }

    public void UpdateMetadataBadges(bool outlineChanged = true)
    {
        _cachedWordCount = Document.WordCount;
        MicroMetadataBadge = $"{_cachedWordCount}w";
        ContextStatusText = $"{Document.Blocks.Count} blocks • {_cachedWordCount:N0} words";
        OnPropertyChanged(nameof(StatusSnapshot));
        if (outlineChanged)
        {
            OnPropertyChanged(nameof(NavigationOutline));
        }
    }

    private void RenumberLists()
    {
        var counters = new int[6];
        foreach (var b in Blocks)
        {
            if (b.BackingParagraph is { ListKind: FlowListKind.Numbered } p)
            {
                int lvl = Math.Clamp(p.ListLevel, 0, 5);
                counters[lvl]++;
                for (int i = lvl + 1; i < 6; i++) counters[i] = 0;
                b.ListNumber = counters[lvl];
            }
            else if (b.BackingParagraph is not { ListKind: FlowListKind.Bullet })
            {
                Array.Clear(counters);
            }
        }
    }

    private void RecordUndo(FlowTransactionKind kind, FlowPosition afterCaret, bool breaksCoalescing = false)
    {
        _history.Record(kind, Document, Selection, afterCaret, breaksCoalescing);
        NotifyUndoRedo();
    }

    private void NotifyUndoRedo()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public FlowPosition ClampPosition(FlowPosition pos)
    {
        if (Document.Blocks.Count == 0) return new FlowPosition(0, 0);
        int bIdx = Math.Clamp(pos.BlockIndex, 0, Document.Blocks.Count - 1);
        var block = Document.Blocks[bIdx];
        if (block is FlowTableBlock tbl && tbl.Rows.Count > 0)
        {
            int r = Math.Clamp(pos.TableRow < 0 ? 0 : pos.TableRow, 0, tbl.Rows.Count - 1);
            int c = Math.Clamp(pos.TableCol < 0 ? 0 : pos.TableCol, 0, Math.Max(0, tbl.Rows[r].Cells.Count - 1));
            int len = tbl.Rows[r].Cells[c].Text.Length;
            return new FlowPosition(bIdx, Math.Clamp(pos.CharOffset, 0, len), r, c);
        }
        if (block is FlowParagraphBlock p)
        {
            return new FlowPosition(bIdx, Math.Clamp(pos.CharOffset, 0, p.PlainText.Length));
        }
        return new FlowPosition(bIdx, 0);
    }

    public override ValueTask DisposeAsync()
    {
        _spellCheckCts?.Cancel();
        _spellCheckCts?.Dispose();
        _spellCheckCts = null;
        return base.DisposeAsync();
    }
}
