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
    private SearchQuery _lastSearchQuery = new(string.Empty);

    [ObservableProperty]
    private string _searchRegexError = string.Empty;

    [ObservableProperty]
    private string _textContent = string.Empty;

    [ObservableProperty]
    private bool _isMarkdownFile;

    [ObservableProperty]
    private bool _isHtmlFile;

    [ObservableProperty]
    private string _encodingName = "UTF-8";

    [ObservableProperty]
    private string _lineEnding = "LF";

    [ObservableProperty]
    private bool _isLargeFileReadOnly;

    [ObservableProperty]
    private string? _largeFileWarning;

    [ObservableProperty]
    private string? _codeValidationStatus;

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

    public bool SupportsSplitPreview => IsMarkdownFile || IsHtmlFile;
    public bool IsJsonFile => SyntaxExtension == ".json";
    public bool IsXmlFile => SyntaxExtension == ".xml";
    public bool CanFormatStructuredCode => IsJsonFile || IsXmlFile;
    public bool HasLargeFileWarning => !string.IsNullOrWhiteSpace(LargeFileWarning);
    public bool HasCodeValidationStatus => !string.IsNullOrWhiteSpace(CodeValidationStatus);
    public bool IsEditorMode => ViewMode == MarkdownViewMode.Editor;
    public bool IsSplitMode => ViewMode == MarkdownViewMode.SplitPreview;
    public bool IsReaderMode => ViewMode == MarkdownViewMode.CleanReader;
    public bool ShowEditorPane => !SupportsSplitPreview || ViewMode is MarkdownViewMode.Editor or MarkdownViewMode.SplitPreview;
    public bool ShowPreviewPane => SupportsSplitPreview && ViewMode is MarkdownViewMode.SplitPreview or MarkdownViewMode.CleanReader;
    public string SyntaxExtension => Path.GetExtension(OriginalFilePath).ToLowerInvariant();
    public IReadOnlyList<(int Offset, int Length)> SearchMatches => _matches;
    public int ActiveMatchIndex => _activeMatchIndex;

    public override bool CanUndo => !IsReadOnly && (RequestCanUndo?.Invoke() ?? _undoStack.Count > 0);
    public override bool CanRedo => !IsReadOnly && (RequestCanRedo?.Invoke() ?? _redoStack.Count > 0);

    public override WorkspaceCapabilities Capabilities =>
        (IsReadOnly ? WorkspaceCapabilities.None : WorkspaceCapabilities.CanEditText) |
        WorkspaceCapabilities.CanExportPdf |
        WorkspaceCapabilities.CanPrint |
        WorkspaceCapabilities.CanSearch |
        (IsReadOnly ? WorkspaceCapabilities.None : WorkspaceCapabilities.CanReplace) |
        (SupportsSplitPreview ? WorkspaceCapabilities.HasSplitPreview : WorkspaceCapabilities.None);

    public override StatusBarSnapshot StatusSnapshot =>
        new(
            ContextStatusText,
            WordCount: _cachedWordCount,
            LineCount: LineCount,
            FormatLabel: FormatBadgeText,
            EncodingLabel: $"{EncodingName} • {LineEnding}",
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
        UpdateFileKindFlags(filePath);
    }

    private void UpdateFileKindFlags(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        IsMarkdownFile = ext == ".md";
        IsHtmlFile = ext is ".html" or ".htm";
        OnPropertyChanged(nameof(SupportsSplitPreview));
        OnPropertyChanged(nameof(IsJsonFile));
        OnPropertyChanged(nameof(IsXmlFile));
        OnPropertyChanged(nameof(CanFormatStructuredCode));
        OnPropertyChanged(nameof(ShowEditorPane));
        OnPropertyChanged(nameof(ShowPreviewPane));
    }

    public override async Task LoadAsync(CancellationToken ct = default)
    {
        var result = await MarkdownTextService.LoadWithMetadataAsync(OriginalFilePath, ct);
        EncodingName = result.EncodingName;
        LineEnding = result.LineEnding;
        bool fileIsReadOnly = false;
        try { fileIsReadOnly = new FileInfo(OriginalFilePath).IsReadOnly; } catch { /* ignore */ }
        IsLargeFileReadOnly = result.IsTruncatedLargeFile;
        IsReadOnly = fileIsReadOnly || result.IsTruncatedLargeFile;
        LargeFileWarning = result.IsTruncatedLargeFile
            ? $"Large file ({DocumentFormatHelper.FormatFileSize(result.FileSizeBytes)}): opened the first 512 KB in read-only preview mode to keep the editor responsive."
            : null;
        OnPropertyChanged(nameof(HasLargeFileWarning));
        SetInitialText(result.Content);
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
            if (SupportsSplitPreview && ShowPreviewPane)
            {
                RequestMarkdownPreviewRefresh?.Invoke();
            }
        }
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    public void UpdateTextFromEditor(string text)
    {
        if (IsReadOnly || string.Equals(TextContent, text, StringComparison.Ordinal)) return;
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
    partial void OnEncodingNameChanged(string value) => UpdateContextStatus();
    partial void OnLineEndingChanged(string value) => UpdateContextStatus();
    partial void OnLargeFileWarningChanged(string? value) => OnPropertyChanged(nameof(HasLargeFileWarning));
    partial void OnCodeValidationStatusChanged(string? value) => OnPropertyChanged(nameof(HasCodeValidationStatus));

    [RelayCommand]
    private void SetEditorMode() => ViewMode = MarkdownViewMode.Editor;

    [RelayCommand]
    private void SetSplitPreviewMode() => ViewMode = MarkdownViewMode.SplitPreview;

    [RelayCommand]
    private void SetCleanReaderMode() => ViewMode = MarkdownViewMode.CleanReader;

    [RelayCommand]
    private void ToggleWordWrap() => WordWrap = !WordWrap;

    [RelayCommand]
    private void SetEncoding(string? encoding)
    {
        if (string.IsNullOrWhiteSpace(encoding)) return;
        EncodingName = encoding;
        IsDirty = true;
    }

    [RelayCommand]
    private void SetLineEnding(string? eol)
    {
        if (string.IsNullOrWhiteSpace(eol)) return;
        LineEnding = eol.ToUpperInvariant();
        IsDirty = true;
    }

    [RelayCommand]
    private void FormatStructuredCode()
    {
        if (IsReadOnly) return;
        if (IsJsonFile)
        {
            if (MarkdownTextService.TryFormatJson(TextContent, out string formatted, out string? error))
            {
                UpdateTextFromEditor(formatted);
                CodeValidationStatus = "Valid JSON (formatted)";
            }
            else
            {
                CodeValidationStatus = error;
            }
        }
        else if (IsXmlFile)
        {
            if (MarkdownTextService.TryFormatXml(TextContent, out string formatted, out string? error))
            {
                UpdateTextFromEditor(formatted);
                CodeValidationStatus = "Valid XML (formatted)";
            }
            else
            {
                CodeValidationStatus = error;
            }
        }
    }

    public void RunSearch(string query) => RunSearch(new SearchQuery(query ?? string.Empty));

    public void RunSearch(SearchQuery query)
    {
        _lastSearchQuery = query;
        FindQuery = query.Query ?? string.Empty;
        _matches.Clear();
        _activeMatchIndex = -1;
        SearchRegexError = string.Empty;

        if (!string.IsNullOrEmpty(FindQuery) && !string.IsNullOrEmpty(TextContent))
        {
            var found = TextReplaceUtility.FindAllMatches(TextContent, query, out string? error);
            if (!string.IsNullOrEmpty(error))
            {
                SearchRegexError = error;
            }
            else
            {
                foreach (var hit in found)
                {
                    _matches.Add(hit);
                }
            }
        }
        else if (query.UseRegex && !string.IsNullOrEmpty(FindQuery))
        {
            TextReplaceUtility.TryBuildRegex(query, out _, out string? error);
            SearchRegexError = error ?? string.Empty;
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
        SearchRegexError = string.Empty;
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
        RunSearch(query);
        return Task.FromResult(CurrentSearchSummary);
    }

    public override Task<int> ReplaceAsync(SearchQuery query, string replacement, bool replaceAll, CancellationToken ct = default)
    {
        ReplaceText = replacement ?? string.Empty;
        if (replaceAll)
        {
            return Task.FromResult(ReplaceAllMatches(query));
        }

        if (_matches.Count == 0 || _lastSearchQuery != query) RunSearch(query);
        if (_matches.Count == 0) return Task.FromResult(0);
        bool replaced = ReplaceCurrentMatch(query);
        return Task.FromResult(replaced ? 1 : 0);
    }

    public void ReplaceCurrentMatch(string query) => ReplaceCurrentMatch(new SearchQuery(query));

    public bool ReplaceCurrentMatch(SearchQuery query)
    {
        if (string.IsNullOrEmpty(query.Query) || _matches.Count == 0) return false;
        if (_activeMatchIndex < 0 || _activeMatchIndex >= _matches.Count) _activeMatchIndex = 0;
        var (offset, length) = _matches[_activeMatchIndex];
        if (offset < 0 || offset + length > TextContent.Length) return false;

        string segment = TextContent.Substring(offset, length);
        if (!TextReplaceUtility.TryReplaceFirst(segment, query, ReplaceText, out string replacedSegment, out string? error))
        {
            SearchRegexError = error ?? string.Empty;
            return false;
        }

        string updated = TextContent[..offset] + replacedSegment + TextContent[(offset + length)..];
        UpdateTextFromEditor(updated);
        RunSearch(query);
        return true;
    }

    public int ReplaceAllMatches(string query) => ReplaceAllMatches(new SearchQuery(query));

    public int ReplaceAllMatches(SearchQuery query)
    {
        if (string.IsNullOrEmpty(query.Query) || string.IsNullOrEmpty(TextContent)) return 0;
        string updated = TextReplaceUtility.ReplaceAll(TextContent, query, ReplaceText, out int count, out string? error);
        SearchRegexError = error ?? string.Empty;
        if (count == 0 || !string.IsNullOrEmpty(error)) return 0;
        UpdateTextFromEditor(updated);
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
        await MarkdownTextService.SaveAtomicAsync(resolved, TextContent, EncodingName, LineEnding, ct);
        _committedBaseline = TextContent;
        OriginalFilePath = resolved;
        WorkingFilePath = resolved;
        UpdateFileKindFlags(resolved);
        OnPropertyChanged(nameof(Capabilities));
        _undoStack.Clear();
        _redoStack.Clear();
        IsDirty = false;
        RefreshFileMetadata();
        UpdateLineStats();
    }

    public override Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default)
        => DocumentExportService.Default.ExportMarkdownOrHtmlAsync(TextContent, IsHtmlFile, format, targetPath, EncodingName, LineEnding, ct);

    public Task ExportToPdfAsync(string targetPdfPath, CancellationToken ct = default)
        => PdfFormatExporter.ExportFlowDocumentAsync(
            IsHtmlFile
                ? PdfStudio.Core.Formats.Html.HtmlToFlowConverter.Convert(TextContent)
                : FlowMarkdownConverter.FromMarkdown(TextContent),
            targetPdfPath, ct);

    public override IPrintableDocument? GetPrintableDocument()
    {
        string snapshot = TextContent;
        bool isHtml = IsHtmlFile;
        return new PdfStudio.App.Services.PdfExportBackedPrintableDocument(
            DisplayName,
            (path, ct) => PdfFormatExporter.ExportFlowDocumentAsync(
                isHtml
                    ? PdfStudio.Core.Formats.Html.HtmlToFlowConverter.Convert(snapshot)
                    : FlowMarkdownConverter.FromMarkdown(snapshot),
                path, ct));
    }

    public override DocumentTabViewModel? CreateDuplicate(string copyPath, Func<string, string>? createTempFilePath = null)
    {
        var copy = new MarkdownTextWorkspaceViewModel(copyPath) { IsLoaded = true };
        copy.SetInitialText(TextContent);
        copy.IsDirty = true;
        return copy;
    }

    private string _lastOutlineSignature = string.Empty;
    private IReadOnlyList<OutlineNode> _cachedOutline = [];

    private IReadOnlyList<OutlineNode> BuildMarkdownOutline()
    {
        if (!IsMarkdownFile || string.IsNullOrEmpty(TextContent))
        {
            _lastOutlineSignature = string.Empty;
            _cachedOutline = [];
            return _cachedOutline;
        }

        string sig = ComputeHeadingSignature(TextContent);
        if (string.Equals(sig, _lastOutlineSignature, StringComparison.Ordinal))
        {
            return _cachedOutline;
        }

        _lastOutlineSignature = sig;
        var list = new List<OutlineNode>();
        ReadOnlySpan<char> span = TextContent.AsSpan();
        int lineNo = 1;
        while (span.Length > 0)
        {
            int nl = span.IndexOf('\n');
            ReadOnlySpan<char> rawLine = nl >= 0 ? span[..nl] : span;
            span = nl >= 0 ? span[(nl + 1)..] : default;

            ReadOnlySpan<char> line = rawLine.TrimEnd('\r');
            if (line.Length > 1 && line[0] == '#')
            {
                int hashes = 0;
                while (hashes < line.Length && hashes < 6 && line[hashes] == '#') hashes++;
                if (hashes < line.Length && line[hashes] == ' ')
                {
                    ReadOnlySpan<char> titleSpan = line[(hashes + 1)..].Trim();
                    if (!titleSpan.IsEmpty)
                    {
                        list.Add(new OutlineNode(titleSpan.ToString(), TargetAnchor: $"line:{lineNo}", Level: hashes - 1));
                    }
                }
            }
            lineNo++;
        }

        _cachedOutline = list;
        return _cachedOutline;
    }

    private static string ComputeHeadingSignature(string text)
    {
        var sb = new System.Text.StringBuilder();
        ReadOnlySpan<char> span = text.AsSpan();
        int lineNo = 1;
        while (span.Length > 0)
        {
            int nl = span.IndexOf('\n');
            ReadOnlySpan<char> rawLine = nl >= 0 ? span[..nl] : span;
            span = nl >= 0 ? span[(nl + 1)..] : default;

            ReadOnlySpan<char> line = rawLine.TrimEnd('\r');
            if (line.Length > 1 && line[0] == '#')
            {
                int hashes = 0;
                while (hashes < line.Length && hashes < 6 && line[hashes] == '#') hashes++;
                if (hashes < line.Length && line[hashes] == ' ')
                {
                    sb.Append(lineNo).Append(':').Append(hashes).Append(':').Append(line[(hashes + 1)..].Trim()).Append('\n');
                }
            }
            lineNo++;
        }
        return sb.ToString();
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

        if (IsMarkdownFile)
        {
            string sig = ComputeHeadingSignature(TextContent);
            if (!string.Equals(sig, _lastOutlineSignature, StringComparison.Ordinal))
            {
                OnPropertyChanged(nameof(NavigationOutline));
            }
        }
        else if (_cachedOutline.Count > 0)
        {
            _lastOutlineSignature = string.Empty;
            _cachedOutline = [];
            OnPropertyChanged(nameof(NavigationOutline));
        }
    }

    private void UpdateContextStatus()
    {
        ContextStatusText = $"{EncodingName} • {LineEnding} • {FormatDisplayName} • {LineCount} lines • Ln {CaretLine}, Col {CaretColumn}";
        OnPropertyChanged(nameof(StatusSnapshot));
    }
}
