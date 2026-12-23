using PdfStudio.Core.Documents;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public sealed record PdfTextSelectionSpan(
    int StartPageIndex,
    int StartCharIndex,
    int EndPageIndex,
    int EndCharIndex)
{
    public bool IsNormalizedOrder =>
        StartPageIndex < EndPageIndex || (StartPageIndex == EndPageIndex && StartCharIndex <= EndCharIndex);

    public PdfTextSelectionSpan Normalized() => IsNormalizedOrder
        ? this
        : new PdfTextSelectionSpan(EndPageIndex, EndCharIndex, StartPageIndex, StartCharIndex);
}

public sealed class PdfWorkspaceViewModel : DocumentTabViewModel
{
    private IReadOnlyList<OutlineNode> _navigationOutline = [];

    public StructuralEditPlan EditPlan { get; set; } = new();
    public Stack<(string WorkingPath, StructuralEditPlan Plan)> UndoStack { get; } = new();
    public Stack<(string WorkingPath, StructuralEditPlan Plan)> RedoStack { get; } = new();
    public string? Password { get; set; }
    public int CurrentPage { get; set; } = 1;
    public int ZoomPercent { get; set; } = 100;

    public Dictionary<int, PdfPageTextLayout> TextLayoutCache { get; } = new();
    public PdfTextSelectionSpan? ActiveSelection { get; set; }

    public Func<string, CancellationToken, Task>? SaveHandler { get; set; }
    public Func<string, CancellationToken, Task>? ExportPdfHandler { get; set; }
    public Action? UndoHandler { get; set; }
    public Action? RedoHandler { get; set; }
    public Action<double>? ZoomHandler { get; set; }
    public Func<SearchQuery, CancellationToken, Task<SearchSummary>>? FindHandler { get; set; }
    public Action? NextMatchHandler { get; set; }
    public Action? PreviousMatchHandler { get; set; }
    public Action? ClearSearchHandler { get; set; }
    public Func<SearchSummary>? SearchSummaryProvider { get; set; }
    public Func<IPrintableDocument?>? PrintableProvider { get; set; }

    private bool _isDarkInvertEnabled;
    public bool IsDarkInvertEnabled
    {
        get => _isDarkInvertEnabled;
        set => SetProperty(ref _isDarkInvertEnabled, value);
    }

    public override bool CanUndo => UndoStack.Count > 0;
    public override bool CanRedo => RedoStack.Count > 0;

    public override WorkspaceCapabilities Capabilities =>
        WorkspaceCapabilities.HasPages |
        WorkspaceCapabilities.HasPdfTools |
        WorkspaceCapabilities.CanExportPdf |
        WorkspaceCapabilities.CanPrint |
        WorkspaceCapabilities.CanSearch |
        WorkspaceCapabilities.CanZoom;

    public override StatusBarSnapshot StatusSnapshot
    {
        get
        {
            int count = Math.Max(1, EditPlan.Entries.Count);
            return new StatusBarSnapshot(
                ContextStatusText,
                CurrentPage: Math.Clamp(CurrentPage, 1, count),
                TotalPages: count,
                FormatLabel: "PDF",
                ZoomPercent: ZoomPercent);
        }
    }

    public override IReadOnlyList<OutlineNode> NavigationOutline => _navigationOutline;

    public override SearchSummary CurrentSearchSummary =>
        SearchSummaryProvider?.Invoke() ?? SearchSummary.Empty;

    public PdfWorkspaceViewModel(string filePath)
        : base(filePath, DocumentFormatKind.Pdf)
    {
        UpdateMetadataBadges();
    }

    public void SetPdfOutline(IEnumerable<PdfOutlineNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        _navigationOutline = nodes.Select(n => OutlineNode.FromPdfOutline(n)).ToList();
        OnPropertyChanged(nameof(NavigationOutline));
    }

    public void UpdateMetadataBadges()
    {
        int count = Math.Max(1, EditPlan.Entries.Count);
        MicroMetadataBadge = $"{count}p";
        ContextStatusText = $"Page {Math.Clamp(CurrentPage, 1, count)} of {count} • {ZoomPercent}%";
        OnPropertyChanged(nameof(StatusSnapshot));
    }

    public void ClearTextLayoutCache()
    {
        TextLayoutCache.Clear();
        ActiveSelection = null;
    }

    public override async Task SaveAsync(string? targetPath = null, CancellationToken ct = default)
    {
        string resolved = string.IsNullOrWhiteSpace(targetPath) ? OriginalFilePath : targetPath;
        if (SaveHandler is not null)
        {
            await SaveHandler(resolved, ct);
        }
    }

    public override async Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default)
    {
        if (format == ExportFormat.Pdf && ExportPdfHandler is not null)
        {
            await ExportPdfHandler(targetPath, ct);
            return new ExportResult(true, targetPath, "Exported PDF");
        }
        return await base.ExportAsync(format, targetPath, ct);
    }

    public override void Undo() => UndoHandler?.Invoke();
    public override void Redo() => RedoHandler?.Invoke();

    public override void ApplyZoom(double zoomPercent)
    {
        int clamped = Math.Clamp((int)Math.Round(zoomPercent), 25, 400);
        ZoomPercent = clamped;
        UpdateMetadataBadges();
        ZoomHandler?.Invoke(clamped);
    }

    public override Task<SearchSummary> FindAsync(SearchQuery query, CancellationToken ct = default)
        => FindHandler is not null ? FindHandler(query, ct) : Task.FromResult(SearchSummary.Empty);

    public override void NextSearchMatch() => NextMatchHandler?.Invoke();
    public override void PreviousSearchMatch() => PreviousMatchHandler?.Invoke();
    public override void ClearSearch() => ClearSearchHandler?.Invoke();

    public override IPrintableDocument? GetPrintableDocument()
        => PrintableProvider?.Invoke()
           ?? (EditPlan.Entries.Count > 0 ? new PdfStudio.App.Services.PdfPrintableDocument(this) : null);

    public override DocumentTabViewModel? CreateDuplicate(string copyPath, Func<string, string>? createTempFilePath = null)
    {
        var copy = new PdfWorkspaceViewModel(copyPath) { Password = Password, IsLoaded = true };
        if (File.Exists(WorkingFilePath) && createTempFilePath is not null)
        {
            string tempCopy = createTempFilePath("dup");
            File.Copy(WorkingFilePath, tempCopy, overwrite: true);
            copy.WorkingFilePath = tempCopy;
        }
        copy.EditPlan.RestoreFrom(EditPlan.Clone());
        copy.EditPlan.HasChanges = true;
        copy.IsDirty = true;
        copy.UpdateMetadataBadges();
        return copy;
    }
}
