using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Formats;
using PdfStudio.Editing.PdfSharp;

namespace PdfStudio.App.ViewModels;

public enum MarkdownViewMode
{
    Editor,
    SplitPreview,
    CleanReader
}

public sealed partial class MarkdownTextWorkspaceViewModel : DocumentTabViewModel
{
    private readonly Stack<string> _undoStack = new();
    private readonly Stack<string> _redoStack = new();
    private string _committedBaseline = string.Empty;
    private bool _suppressHistory;
    private readonly List<(int Offset, int Length)> _matches = [];
    private int _activeMatchIndex = -1;
    private int _cachedWordCount;

    [ObservableProperty]
    private string _textContent = string.Empty;

    [ObservableProperty]
    private bool _isMarkdownFile;

    [ObservableProperty]
    private MarkdownViewMode _viewMode = MarkdownViewMode.Editor;

    [ObservableProperty]
    private bool _wordWrap = true;

    [ObservableProperty]
    private int _caretLine = 1;

    [ObservableProperty]
    private int _caretColumn = 1;

    [ObservableProperty]
    private int _lineCount = 1;

    [ObservableProperty]
    private string _findQuery = string.Empty;

    [ObservableProperty]
    private string _replaceText = string.Empty;

    [ObservableProperty]
    private string _searchStatusLabel = "0 of 0";

    public bool IsEditorMode => ViewMode == MarkdownViewMode.Editor;
    public bool IsSplitMode => ViewMode == MarkdownViewMode.SplitPreview;
    public bool IsReaderMode => ViewMode == MarkdownViewMode.CleanReader;
    public bool ShowEditorPane => !IsMarkdownFile || ViewMode is MarkdownViewMode.Editor or MarkdownViewMode.SplitPreview;
    public bool ShowPreviewPane => IsMarkdownFile && ViewMode is MarkdownViewMode.SplitPreview or MarkdownViewMode.CleanReader;
    public string SyntaxExtension => Path.GetExtension(OriginalFilePath).ToLowerInvariant();
    public IReadOnlyList<(int Offset, int Length)> SearchMatches => _matches;
    public int ActiveMatchIndex => _activeMatchIndex;

    public override bool CanUndo => RequestCanUndo?.Invoke() ?? _undoStack.Count > 0;
    public override bool CanRedo => RequestCanRedo?.Invoke() ?? _redoStack.Count > 0;

    public override WorkspaceCapabilities Capabilities =>
        WorkspaceCapabilities.CanEditText |
        WorkspaceCapabilities.CanExportPdf |
        WorkspaceCapabilities.CanPrint |
        WorkspaceCapabilities.CanSearch |
        WorkspaceCapabilities.CanReplace |
        (IsMarkdownFile ? WorkspaceCapabilities.HasSplitPreview : WorkspaceCapabilities.None);

    public override StatusBarSnapshot StatusSnapshot =>
        new(
            ContextStatusText,
            WordCount: _cachedWordCount,
            LineCount: LineCount,
            FormatLabel: FormatBadgeText,
            EncodingLabel: "UTF-8",
            SelectionOrPositionLabel: $"Ln {CaretLine}, Col {CaretColumn}");

    public override IReadOnlyList<OutlineNode> NavigationOutline => BuildMarkdownOutline();
    public override SearchSummary CurrentSearchSummary => new(_matches.Count, _activeMatchIndex);

    public Func<bool>? RequestCanUndo { get; set; }
    public Func<bool>? RequestCanRedo { get; set; }
    public Action? RequestEditorUndo { get; set; }
    public Action? RequestEditorRedo { get; set; }
    public event Action<(int Offset, int Length)>? RequestSelectRange;
    public event Action<int>? RequestScrollToLine;
    public event Action? RequestRefreshSearchHighlights;
    public event Action? RequestMarkdownPreviewRefresh;

    public void ScrollToLine(int oneBasedLine)
    {
        CaretLine = Math.Clamp(oneBasedLine, 1, Math.Max(1, LineCount));
        RequestScrollToLine?.Invoke(CaretLine);
    }

    public MarkdownTextWorkspaceViewModel(string filePath)
        : base(filePath, DocumentFormatKind.MarkdownText)
    {
        _isMarkdownFile = string.Equals(Path.GetExtension(filePath), ".md", StringComparison.OrdinalIgnoreCase);
    }

    public override async Task LoadAsync(CancellationToken ct = default)
    {
        string text = await MarkdownTextService.LoadAsync(OriginalFilePath, ct);
        SetInitialText(text);
    }

    public void SetInitialText(string text)
    {
        _suppressHistory = true;
        try
        {
            _committedBaseline = text ?? string.Empty;
            TextContent = _committedBaseline;
            _undoStack.Clear();
            _redoStack.Clear();
            IsDirty = false;
            UpdateLineStats();
        }
        finally
        {
            _suppressHistory = false;
        }
    }

    partial void OnTextContentChanged(string value)
    {
        if (!_suppressHistory)
        {
            IsDirty = !string.Equals(value, _committedBaseline, StringComparison.Ordinal);
            UpdateLineStats();
            if (IsMarkdownFile && ShowPreviewPane)
            {
                RequestMarkdownPreviewRefresh?.Invoke();
            }
        }
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public void UpdateTextFromEditor(string text)
    {
        if (string.Equals(TextContent, text, StringComparison.Ordinal)) return;
        if (!_suppressHistory && RequestEditorUndo is null)
        {
            _undoStack.Push(TextContent);
            _redoStack.Clear();
        }
        TextContent = text;
    }

    partial void OnViewModeChanged(MarkdownViewMode value)
    {
        OnPropertyChanged(nameof(IsEditorMode));
        OnPropertyChanged(nameof(IsSplitMode));
        OnPropertyChanged(nameof(IsReaderMode));
        OnPropertyChanged(nameof(ShowEditorPane));
        OnPropertyChanged(nameof(ShowPreviewPane));
        if (ShowPreviewPane)
        {
            RequestMarkdownPreviewRefresh?.Invoke();
        }
    }

    partial void OnCaretLineChanged(int value) => UpdateContextStatus();
    partial void OnCaretColumnChanged(int value) => UpdateContextStatus();

    [RelayCommand]
    private void SetEditorMode() => ViewMode = MarkdownViewMode.Editor;

    [RelayCommand]
    private void SetSplitPreviewMode() => ViewMode = MarkdownViewMode.SplitPreview;

    [RelayCommand]
    private void SetCleanReaderMode() => ViewMode = MarkdownViewMode.CleanReader;

    [RelayCommand]
    private void ToggleWordWrap() => WordWrap = !WordWrap;

    public void RunSearch(string query)
    {
        FindQuery = query ?? string.Empty;
        _matches.Clear();
        _activeMatchIndex = -1;

        if (!string.IsNullOrEmpty(query) && !string.IsNullOrEmpty(TextContent))
        {
            int idx = 0;
            while ((idx = TextContent.IndexOf(query, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                _matches.Add((idx, query.Length));
                idx += Math.Max(1, query.Length);
            }
        }

        if (_matches.Count > 0)
        {
            _activeMatchIndex = 0;
            RequestSelectRange?.Invoke(_matches[0]);
            SearchStatusLabel = $"1 of {_matches.Count}";
        }
        else
        {
            SearchStatusLabel = "0 of 0";
        }
        RequestRefreshSearchHighlights?.Invoke();
    }

    public override void ClearSearch()
    {
        _matches.Clear();
        _activeMatchIndex = -1;
        SearchStatusLabel = "0 of 0";
        RequestRefreshSearchHighlights?.Invoke();
    }

    public override void NextSearchMatch()
    {
        if (_matches.Count == 0) return;
        _activeMatchIndex = (_activeMatchIndex + 1) % _matches.Count;
        RequestSelectRange?.Invoke(_matches[_activeMatchIndex]);
        SearchStatusLabel = $"{_activeMatchIndex + 1} of {_matches.Count}";
        RequestRefreshSearchHighlights?.Invoke();
    }

    public override void PreviousSearchMatch()
    {
        if (_matches.Count == 0) return;
        _activeMatchIndex = (_activeMatchIndex - 1 + _matches.Count) % _matches.Count;
        RequestSelectRange?.Invoke(_matches[_activeMatchIndex]);
        SearchStatusLabel = $"{_activeMatchIndex + 1} of {_matches.Count}";
        RequestRefreshSearchHighlights?.Invoke();
    }

    public override Task<SearchSummary> FindAsync(SearchQuery query, CancellationToken ct = default)
    {
        RunSearch(query.Query);
        return Task.FromResult(CurrentSearchSummary);
    }

    public override Task<int> ReplaceAsync(SearchQuery query, string replacement, bool replaceAll, CancellationToken ct = default)
    {
        ReplaceText = replacement ?? string.Empty;
        if (replaceAll)
        {
            return Task.FromResult(ReplaceAllMatches(query.Query));
        }

        if (_matches.Count == 0) RunSearch(query.Query);
        int before = _matches.Count;
        if (before == 0) return Task.FromResult(0);
        ReplaceCurrentMatch(query.Query);
        return Task.FromResult(1);
    }

    public void ReplaceCurrentMatch(string query)
    {
        if (string.IsNullOrEmpty(query) || _matches.Count == 0) return;
        if (_activeMatchIndex < 0 || _activeMatchIndex >= _matches.Count) _activeMatchIndex = 0;
        var (offset, length) = _matches[_activeMatchIndex];
        if (offset < 0 || offset + length > TextContent.Length) return;

        string replacement = ReplaceText ?? string.Empty;
        string updated = TextContent[..offset] + replacement + TextContent[(offset + length)..];
        UpdateTextFromEditor(updated);
        RunSearch(query);
    }

    public int ReplaceAllMatches(string query)
    {
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(TextContent)) return 0;
        string replacement = ReplaceText ?? string.Empty;
        int count = 0;
        var sb = new System.Text.StringBuilder();
        int idx = 0;
        int hit;
        while ((hit = TextContent.IndexOf(query, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            sb.Append(TextContent, idx, hit - idx);
            sb.Append(replacement);
            idx = hit + query.Length;
            count++;
        }
        if (count == 0) return 0;
        sb.Append(TextContent, idx, TextContent.Length - idx);
        UpdateTextFromEditor(sb.ToString());
        RunSearch(query);
        return count;
    }

    public override void Undo()
    {
        if (RequestEditorUndo is not null && (RequestCanUndo?.Invoke() ?? false))
        {
            RequestEditorUndo.Invoke();
            return;
        }

        if (_undoStack.Count == 0) return;
        _suppressHistory = true;
        try
        {
            _redoStack.Push(TextContent);
            TextContent = _undoStack.Pop();
            IsDirty = !string.Equals(TextContent, _committedBaseline, StringComparison.Ordinal);
            UpdateLineStats();
        }
        finally
        {
            _suppressHistory = false;
        }
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public override void Redo()
    {
        if (RequestEditorRedo is not null && (RequestCanRedo?.Invoke() ?? false))
        {
            RequestEditorRedo.Invoke();
            return;
        }

        if (_redoStack.Count == 0) return;
        _suppressHistory = true;
        try
        {
            _undoStack.Push(TextContent);
            TextContent = _redoStack.Pop();
            IsDirty = !string.Equals(TextContent, _committedBaseline, StringComparison.Ordinal);
            UpdateLineStats();
        }
        finally
        {
            _suppressHistory = false;
        }
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public override async Task SaveAsync(string? targetPath = null, CancellationToken ct = default)
    {
        string resolved = string.IsNullOrWhiteSpace(targetPath) ? OriginalFilePath : targetPath;
        await MarkdownTextService.SaveAtomicAsync(resolved, TextContent, ct);
        _committedBaseline = TextContent;
        OriginalFilePath = resolved;
        WorkingFilePath = resolved;
        IsMarkdownFile = string.Equals(Path.GetExtension(resolved), ".md", StringComparison.OrdinalIgnoreCase);
        OnPropertyChanged(nameof(Capabilities));
        _undoStack.Clear();
        _redoStack.Clear();
        IsDirty = false;
        RefreshFileMetadata();
        UpdateLineStats();
    }

    public override async Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default)
    {
        switch (format)
        {
            case ExportFormat.Pdf:
                await ExportToPdfAsync(targetPath, ct);
                return new ExportResult(true, targetPath, "Exported PDF");
            case ExportFormat.Markdown:
            case ExportFormat.PlainText:
                await MarkdownTextService.SaveAtomicAsync(targetPath, TextContent, ct);
                return new ExportResult(true, targetPath, $"Exported {format}");
            default:
                return await base.ExportAsync(format, targetPath, ct);
        }
    }

    public async Task ExportToPdfAsync(string targetPdfPath, CancellationToken ct = default)
    {
        bool mono = SyntaxExtension is ".json" or ".xml" or ".log";
        await PdfFormatExporter.ExportTextAsync(TextContent, targetPdfPath, mono, ct);
    }

    public override DocumentTabViewModel? CreateDuplicate(string copyPath, Func<string, string>? createTempFilePath = null)
    {
        var copy = new MarkdownTextWorkspaceViewModel(copyPath) { IsLoaded = true };
        copy.SetInitialText(TextContent);
        copy.IsDirty = true;
        return copy;
    }

    private IReadOnlyList<OutlineNode> BuildMarkdownOutline()
    {
        if (!IsMarkdownFile || string.IsNullOrEmpty(TextContent)) return [];
        var list = new List<OutlineNode>();
        int lineNo = 1;
        foreach (string rawLine in TextContent.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.StartsWith('#'))
            {
                int hashes = 0;
                while (hashes < line.Length && hashes < 6 && line[hashes] == '#') hashes++;
                if (hashes < line.Length && line[hashes] == ' ')
                {
                    string title = line[(hashes + 1)..].Trim();
                    if (!string.IsNullOrEmpty(title))
                    {
                        list.Add(new OutlineNode(title, TargetAnchor: $"line:{lineNo}", Level: hashes - 1));
                    }
                }
            }
            lineNo++;
        }
        return list;
    }

    private void UpdateLineStats()
    {
        int lines = 1;
        int words = 0;
        bool inWord = false;
        foreach (char ch in TextContent)
        {
            if (ch == '\n') lines++;
            if (char.IsWhiteSpace(ch))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                words++;
                inWord = true;
            }
        }
        LineCount = lines;
        _cachedWordCount = words;
        MicroMetadataBadge = $"{lines}L";
        UpdateContextStatus();
        OnPropertyChanged(nameof(NavigationOutline));
    }

    private void UpdateContextStatus()
    {
        ContextStatusText = $"UTF-8 • {FormatDisplayName} • {LineCount} lines • Ln {CaretLine}, Col {CaretColumn}";
        OnPropertyChanged(nameof(StatusSnapshot));
    }
}
