using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Formats;
using PdfStudio.Editing.PdfSharp;

namespace PdfStudio.App.ViewModels;

public sealed class SpreadsheetRowViewModel : ObservableObject
{
    private readonly List<string> _cells;
    private readonly List<SpreadsheetCellMetadata?> _metadata;
    private readonly Action? _onCellEdited;

    public SpreadsheetRowViewModel(
        IEnumerable<string> values,
        int minColumns,
        Action? onCellEdited = null,
        IEnumerable<SpreadsheetCellMetadata?>? metadata = null)
    {
        _cells = [.. values];
        _metadata = metadata is not null ? metadata.Select(m => m?.Clone()).ToList() : [];
        int targetCols = Math.Max(minColumns, _cells.Count);
        while (_cells.Count < targetCols)
        {
            _cells.Add(string.Empty);
        }
        while (_metadata.Count < _cells.Count)
        {
            _metadata.Add(null);
        }
        _onCellEdited = onCellEdited;
    }

    public int CellCount => _cells.Count;
    public bool HasFormulaCell => _metadata.Any(m => m?.FormulaText is not null);

    public string this[int index]
    {
        get => index >= 0 && index < _cells.Count ? _cells[index] : string.Empty;
        set
        {
            if (index < 0) return;
            while (_cells.Count <= index)
            {
                _cells.Add(string.Empty);
                _metadata.Add(null);
            }
            while (_metadata.Count <= index)
            {
                _metadata.Add(null);
            }
            string next = value ?? string.Empty;
            if (!string.Equals(_cells[index], next, StringComparison.Ordinal))
            {
                _cells[index] = next;
                OnPropertyChanged("Item[]");
                _onCellEdited?.Invoke();
            }
        }
    }

    public void InsertCellAt(int index, string value = "")
    {
        int clamped = Math.Clamp(index, 0, _cells.Count);
        _cells.Insert(clamped, value);
        while (_metadata.Count < _cells.Count - 1) _metadata.Add(null);
        _metadata.Insert(Math.Clamp(clamped, 0, _metadata.Count), null);
        OnPropertyChanged("Item[]");
    }

    public void RemoveCellAt(int index)
    {
        if (index >= 0 && index < _cells.Count)
        {
            _cells.RemoveAt(index);
            if (index < _metadata.Count)
            {
                _metadata.RemoveAt(index);
            }
            OnPropertyChanged("Item[]");
        }
    }

    public void EnsureColumns(int count)
    {
        bool changed = false;
        while (_cells.Count < count)
        {
            _cells.Add(string.Empty);
            _metadata.Add(null);
            changed = true;
        }
        while (_metadata.Count < _cells.Count)
        {
            _metadata.Add(null);
        }
        if (changed) OnPropertyChanged("Item[]");
    }

    public SpreadsheetCellMetadata? GetMetadata(int index) =>
        index >= 0 && index < _metadata.Count ? _metadata[index] : null;

    public void SetMetadata(int index, SpreadsheetCellMetadata? meta)
    {
        if (index < 0) return;
        while (_metadata.Count <= index) _metadata.Add(null);
        _metadata[index] = meta;
        OnPropertyChanged("Item[]");
    }

    public void SetValueSilent(int index, string value)
    {
        if (index < 0) return;
        while (_cells.Count <= index) { _cells.Add(string.Empty); _metadata.Add(null); }
        _cells[index] = value ?? string.Empty;
        OnPropertyChanged("Item[]");
    }

    public List<string> ToList() => [.. _cells];
    public List<SpreadsheetCellMetadata?> ToMetadataList() => _metadata.Select(m => m?.Clone()).ToList();
}

public sealed partial class SpreadsheetSheetViewModel : ObservableObject
{
    private readonly Action _onEdited;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private int _columnCount;

    [ObservableProperty]
    private bool _freezeTopRow;

    public ObservableCollection<SpreadsheetRowViewModel> Rows { get; } = [];
    public List<SpreadsheetColumnWidth> ColumnWidths { get; } = [];
    public bool FormulaMutated { get; set; }

    public SpreadsheetSheetViewModel(SpreadsheetSheetData data, Action onEdited)
    {
        _name = data.Name;
        _onEdited = onEdited;
        _columnCount = Math.Max(1, data.ColumnCount);
        _freezeTopRow = data.FreezeTopRow;
        FormulaMutated = data.FormulaMutated;

        foreach (var cw in data.ColumnWidths)
        {
            ColumnWidths.Add(cw.Clone());
        }

        for (int i = 0; i < data.Rows.Count; i++)
        {
            var metaRow = i < data.CellMetadata.Count ? data.CellMetadata[i] : null;
            Rows.Add(new SpreadsheetRowViewModel(data.Rows[i], _columnCount, onEdited, metaRow));
        }

        if (Rows.Count == 0)
        {
            Rows.Add(new SpreadsheetRowViewModel([], _columnCount, onEdited));
        }
    }

    public bool HasAnyFormula => Rows.Any(r => r.HasFormulaCell);

    public double? GetColumnWidthPixels(int colIdx)
    {
        uint oneBased = (uint)(colIdx + 1);
        var match = ColumnWidths.FirstOrDefault(w => oneBased >= w.Min && oneBased <= w.Max && w.Width > 0);
        if (match is null) return null;
        return Math.Clamp(match.Width * 7.5 + 12.0, 48.0, 480.0);
    }

    public SpreadsheetSheetData ToData()
    {
        var data = new SpreadsheetSheetData
        {
            Name = Name,
            FormulaMutated = FormulaMutated,
            FreezeTopRow = FreezeTopRow
        };
        foreach (var cw in ColumnWidths)
        {
            data.ColumnWidths.Add(cw.Clone());
        }
        foreach (var row in Rows)
        {
            data.Rows.Add(row.ToList());
            data.CellMetadata.Add(row.ToMetadataList());
        }
        return data;
    }
}

public sealed record SpreadsheetCellMatch(int SheetIndex, int RowIndex, int ColumnIndex);

public sealed partial class SpreadsheetWorkspaceViewModel : DocumentTabViewModel
{
    private byte[]? _originalPackageBytes;
    private readonly Stack<SpreadsheetWorkbookData> _undoStack = new();
    private readonly Stack<SpreadsheetWorkbookData> _redoStack = new();
    private bool _suppressCellEditUndo;
    private bool _syncingSearchQuery;
    private readonly List<SpreadsheetCellMatch> _searchMatches = [];
    private int _activeSearchMatchIndex = -1;
    private SearchQuery _lastSearchQuery = new(string.Empty);
    private int _lastSortedColumn = -1;
    private bool _lastSortAscending;

    public ObservableCollection<SpreadsheetSheetViewModel> Sheets { get; } = [];

    [ObservableProperty]
    private SpreadsheetSheetViewModel? _activeSheet;

    [ObservableProperty]
    private int _selectedRowIndex = -1;

    [ObservableProperty]
    private int _selectedColumnIndex = 0;

    [ObservableProperty]
    private SpreadsheetRowViewModel? _selectedRow;

    [ObservableProperty]
    private string _findQuery = string.Empty;

    [ObservableProperty]
    private string _replaceText = string.Empty;

    [ObservableProperty]
    private string _searchStatusLabel = "0 of 0";

    public override bool CanUndo => _undoStack.Count > 0;
    public override bool CanRedo => _redoStack.Count > 0;

    public override WorkspaceCapabilities Capabilities =>
        WorkspaceCapabilities.CanEditText |
        WorkspaceCapabilities.HasFormulaBar |
        WorkspaceCapabilities.CanExportPdf |
        WorkspaceCapabilities.CanPrint |
        WorkspaceCapabilities.CanSearch |
        WorkspaceCapabilities.CanReplace;

    public override StatusBarSnapshot StatusSnapshot
    {
        get
        {
            string sheetName = ActiveSheet?.Name ?? "Sheet1";
            string coord = SelectedRowIndex >= 0
                ? $"{sheetName}!{SpreadsheetService.GetCellReference(SelectedRowIndex, Math.Max(0, SelectedColumnIndex))}"
                : sheetName;
            string ext = Path.GetExtension(OriginalFilePath).ToLowerInvariant();
            string? encLabel = ext is ".csv" or ".tsv"
                ? $"{_detectedEncodingName} ({(_detectedDelimiter == '\t' ? "Tab" : _detectedDelimiter.ToString())})"
                : null;
            return new StatusBarSnapshot(
                ContextStatusText,
                FormatLabel: FormatBadgeText,
                EncodingLabel: encLabel,
                SelectionOrPositionLabel: coord);
        }
    }

    public override IReadOnlyList<OutlineNode> NavigationOutline =>
        Sheets.Select((s, idx) => new OutlineNode(s.Name, TargetPageIndex: idx, Level: 0)).ToList();

    public override SearchSummary CurrentSearchSummary => new(_searchMatches.Count, _activeSearchMatchIndex);

    public IReadOnlyList<SpreadsheetCellMatch> SearchMatches => _searchMatches;
    public int ActiveSearchMatchIndex => _activeSearchMatchIndex;
    public int SearchMatchCount => _searchMatches.Count;
    public int ActiveSearchMatchNumber => _activeSearchMatchIndex >= 0 ? _activeSearchMatchIndex + 1 : 0;

    public event Action? RequestRebuildColumns;
    public event Action<int, int>? RequestScrollToCell;
    public event Action? RequestBeginCellEdit;

    public SpreadsheetWorkspaceViewModel(string filePath)
        : base(filePath, DocumentFormatKind.Spreadsheet)
    {
        if (Path.GetExtension(filePath).Equals(".xls", StringComparison.OrdinalIgnoreCase))
        {
            IsReadOnly = true;
        }
    }

    public override async Task LoadAsync(CancellationToken ct = default)
    {
        var data = await SpreadsheetService.LoadAsync(OriginalFilePath, ct);
        ApplyWorkbookData(data);
        _undoStack.Clear();
        _redoStack.Clear();
        IsDirty = false;
        UpdateMetadataBadges();
    }

    public void LoadFromWorkbook(SpreadsheetWorkbookData data)
    {
        ApplyWorkbookData(data);
        _undoStack.Clear();
        _redoStack.Clear();
        IsDirty = false;
        UpdateMetadataBadges();
    }

    private void ApplyWorkbookData(SpreadsheetWorkbookData data, int? preferredSheetIndex = null)
    {
        _suppressCellEditUndo = true;
        try
        {
            _originalPackageBytes = data.OriginalPackageBytes;
            _detectedDelimiter = data.DetectedDelimiter;
            _detectedEncodingName = data.DetectedEncodingName;
            LegacyBannerMessage = data.LegacyBannerMessage;
            Sheets.Clear();
            foreach (var sheet in data.Sheets)
            {
                Sheets.Add(new SpreadsheetSheetViewModel(sheet, OnCellEdited));
            }
            if (Sheets.Count == 0)
            {
                Sheets.Add(new SpreadsheetSheetViewModel(new SpreadsheetSheetData { Name = "Sheet1" }, OnCellEdited));
            }
            int idx = Math.Clamp(preferredSheetIndex ?? 0, 0, Sheets.Count - 1);
            SelectSheet(Sheets[idx]);
        }
        finally
        {
            _suppressCellEditUndo = false;
        }
    }

    public SpreadsheetWorkbookData BuildWorkbookData()
    {
        var wb = new SpreadsheetWorkbookData
        {
            OriginalPackageBytes = _originalPackageBytes,
            DetectedDelimiter = _detectedDelimiter,
            DetectedEncodingName = _detectedEncodingName,
            LegacyBannerMessage = LegacyBannerMessage
        };
        foreach (var s in Sheets)
        {
            wb.Sheets.Add(s.ToData());
        }
        return wb;
    }

    public void CaptureUndoSnapshotBeforeCellEdit()
    {
        if (_suppressCellEditUndo) return;
        _undoStack.Push(BuildWorkbookData());
        _redoStack.Clear();
        NotifyUndoRedo();
    }

    public void CommitPendingCellEditSnapshot(SpreadsheetWorkbookData? snapshot)
    {
        if (_suppressCellEditUndo || snapshot is null) return;
        _undoStack.Push(snapshot);
        _redoStack.Clear();
        IsDirty = true;
        NotifyUndoRedo();
        SyncFormulaBarFromSelection();
        UpdateMetadataBadges();
    }

    private void PushUndoSnapshot()
    {
        _undoStack.Push(BuildWorkbookData());
        _redoStack.Clear();
        NotifyUndoRedo();
    }

    private void OnCellEdited()
    {
        if (_suppressCellEditUndo) return;
        IsDirty = true;
        UpdateMetadataBadges();
    }

    public void NotifyCellSelected(int rowIdx, int colIdx)
    {
        SelectedRowIndex = rowIdx;
        SelectedColumnIndex = colIdx;
        SyncFormulaBarFromSelection();
        UpdateMetadataBadges();
    }

    [RelayCommand]
    private void SelectSheet(SpreadsheetSheetViewModel? sheet)
    {
        if (sheet is null) return;
        foreach (var s in Sheets) s.IsActive = ReferenceEquals(s, sheet);
        ActiveSheet = sheet;
        SelectedRowIndex = sheet.Rows.Count > 0 ? 0 : -1;
        SelectedColumnIndex = 0;
        SyncFormulaBarFromSelection();
        UpdateMetadataBadges();
        RequestRebuildColumns?.Invoke();
    }

    [RelayCommand]
    private void AddSheet()
    {
        PushUndoSnapshot();
        var data = new SpreadsheetSheetData { Name = $"Sheet{Sheets.Count + 1}" };
        data.Rows.Add(["", "", "", ""]);
        var vm = new SpreadsheetSheetViewModel(data, OnCellEdited);
        Sheets.Add(vm);
        SelectSheet(vm);
        IsDirty = true;
        UpdateMetadataBadges();
    }

    [RelayCommand]
    private void InsertRowBelow()
    {
        if (ActiveSheet is null) return;
        PushUndoSnapshot();
        int insertAt = SelectedRowIndex >= 0 && SelectedRowIndex < ActiveSheet.Rows.Count
            ? SelectedRowIndex + 1
            : ActiveSheet.Rows.Count;
        if (ActiveSheet.HasAnyFormula) ActiveSheet.FormulaMutated = true;
        _suppressCellEditUndo = true;
        ActiveSheet.Rows.Insert(insertAt, new SpreadsheetRowViewModel([], ActiveSheet.ColumnCount, OnCellEdited));
        _suppressCellEditUndo = false;
        SelectedRowIndex = insertAt;
        IsDirty = true;
        UpdateMetadataBadges();
    }

    [RelayCommand]
    private void InsertRowAbove()
    {
        if (ActiveSheet is null) return;
        PushUndoSnapshot();
        int insertAt = SelectedRowIndex >= 0 && SelectedRowIndex < ActiveSheet.Rows.Count
            ? SelectedRowIndex
            : 0;
        if (ActiveSheet.HasAnyFormula) ActiveSheet.FormulaMutated = true;
        _suppressCellEditUndo = true;
        ActiveSheet.Rows.Insert(insertAt, new SpreadsheetRowViewModel([], ActiveSheet.ColumnCount, OnCellEdited));
        _suppressCellEditUndo = false;
        SelectedRowIndex = insertAt;
        IsDirty = true;
        UpdateMetadataBadges();
    }

    [RelayCommand]
    private void DeleteSelectedRow()
    {
        if (ActiveSheet is null || ActiveSheet.Rows.Count <= 1) return;
        int idx = SelectedRowIndex >= 0 && SelectedRowIndex < ActiveSheet.Rows.Count
            ? SelectedRowIndex
            : ActiveSheet.Rows.Count - 1;
        PushUndoSnapshot();
        if (ActiveSheet.HasAnyFormula) ActiveSheet.FormulaMutated = true;
        ActiveSheet.Rows.RemoveAt(idx);
        SelectedRowIndex = Math.Clamp(idx, 0, ActiveSheet.Rows.Count - 1);
        IsDirty = true;
        UpdateMetadataBadges();
    }

    [RelayCommand]
    private void InsertColumnRight()
    {
        if (ActiveSheet is null) return;
        PushUndoSnapshot();
        if (ActiveSheet.HasAnyFormula) ActiveSheet.FormulaMutated = true;
        int colIdx = Math.Clamp(SelectedColumnIndex + 1, 0, ActiveSheet.ColumnCount);
        foreach (var row in ActiveSheet.Rows)
        {
            row.InsertCellAt(colIdx, string.Empty);
        }
        ActiveSheet.ColumnCount++;
        SelectedColumnIndex = colIdx;
        IsDirty = true;
        UpdateMetadataBadges();
        RequestRebuildColumns?.Invoke();
    }

    [RelayCommand]
    private void DeleteSelectedColumn()
    {
        if (ActiveSheet is null || ActiveSheet.ColumnCount <= 1) return;
        int colIdx = Math.Clamp(SelectedColumnIndex, 0, ActiveSheet.ColumnCount - 1);
        PushUndoSnapshot();
        if (ActiveSheet.HasAnyFormula) ActiveSheet.FormulaMutated = true;
        foreach (var row in ActiveSheet.Rows)
        {
            row.RemoveCellAt(colIdx);
        }
        ActiveSheet.ColumnCount--;
        SelectedColumnIndex = Math.Clamp(colIdx, 0, ActiveSheet.ColumnCount - 1);
        IsDirty = true;
        UpdateMetadataBadges();
        RequestRebuildColumns?.Invoke();
    }

    [RelayCommand]
    private void SortAscending() => SortActiveColumn(ascending: true);

    [RelayCommand]
    private void SortDescending() => SortActiveColumn(ascending: false);

    public void SortColumnByHeader(int columnIndex)
    {
        bool ascending = _lastSortedColumn == columnIndex ? !_lastSortAscending : true;
        _lastSortedColumn = columnIndex;
        _lastSortAscending = ascending;
        SelectedColumnIndex = columnIndex;
        SortActiveColumn(ascending, columnIndex);
    }

    public void SortActiveColumn(bool ascending, int? columnIndex = null)
    {
        if (ActiveSheet is null || ActiveSheet.Rows.Count <= 1) return;
        int col = Math.Clamp(columnIndex ?? SelectedColumnIndex, 0, Math.Max(0, ActiveSheet.ColumnCount - 1));
        PushUndoSnapshot();
        if (ActiveSheet.HasAnyFormula) ActiveSheet.FormulaMutated = true;

        // Keep row 0 as header if it contains non-numeric text and subsequent rows exist, or sort rows 1..N when row 0 looks like header
        bool preserveHeader = ActiveSheet.Rows.Count > 1 &&
                              !double.TryParse(ActiveSheet.Rows[0][col], NumberStyles.Any, CultureInfo.InvariantCulture, out _);

        int startRow = preserveHeader ? 1 : 0;
        var sortable = ActiveSheet.Rows.Skip(startRow).ToList();
        sortable.Sort((a, b) =>
        {
            int cmp = CompareCellValues(a[col], b[col]);
            return ascending ? cmp : -cmp;
        });

        _suppressCellEditUndo = true;
        try
        {
            for (int i = 0; i < sortable.Count; i++)
            {
                ActiveSheet.Rows[startRow + i] = sortable[i];
            }
        }
        finally
        {
            _suppressCellEditUndo = false;
        }

        IsDirty = true;
        UpdateMetadataBadges();
    }

    private static int CompareCellValues(string a, string b)
    {
        bool aNum = double.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out double da);
        bool bNum = double.TryParse(b, NumberStyles.Float, CultureInfo.InvariantCulture, out double db);
        if (aNum && bNum) return da.CompareTo(db);
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void BeginCellEdit() => RequestBeginCellEdit?.Invoke();

    partial void OnFindQueryChanged(string value)
    {
        if (!_syncingSearchQuery)
        {
            RunSearch(value);
        }
    }

    public void RunSearch(string query) => RunSearch(new SearchQuery(query ?? string.Empty));

    public void RunSearch(SearchQuery query)
    {
        var effective = query with { UseRegex = false };
        _lastSearchQuery = effective;
        string normalized = effective.Query ?? string.Empty;
        if (!string.Equals(FindQuery, normalized, StringComparison.Ordinal))
        {
            _syncingSearchQuery = true;
            try
            {
                FindQuery = normalized;
            }
            finally
            {
                _syncingSearchQuery = false;
            }
        }

        _searchMatches.Clear();
        _activeSearchMatchIndex = -1;

        if (!string.IsNullOrWhiteSpace(normalized))
        {
            for (int s = 0; s < Sheets.Count; s++)
            {
                var sheet = Sheets[s];
                for (int r = 0; r < sheet.Rows.Count; r++)
                {
                    var row = sheet.Rows[r];
                    for (int c = 0; c < sheet.ColumnCount; c++)
                    {
                        if (TextReplaceUtility.FindAllMatches(row[c], effective, out _).Count > 0)
                        {
                            _searchMatches.Add(new SpreadsheetCellMatch(s, r, c));
                        }
                    }
                }
            }
        }

        if (_searchMatches.Count > 0)
        {
            _activeSearchMatchIndex = 0;
            JumpToActiveMatch();
        }
        SearchStatusLabel = _searchMatches.Count > 0 ? $"1 of {_searchMatches.Count}" : "0 of 0";
    }

    public override void NextSearchMatch()
    {
        if (_searchMatches.Count == 0) return;
        _activeSearchMatchIndex = (_activeSearchMatchIndex + 1) % _searchMatches.Count;
        JumpToActiveMatch();
    }

    public override void PreviousSearchMatch()
    {
        if (_searchMatches.Count == 0) return;
        _activeSearchMatchIndex = (_activeSearchMatchIndex - 1 + _searchMatches.Count) % _searchMatches.Count;
        JumpToActiveMatch();
    }

    public override void ClearSearch()
    {
        _syncingSearchQuery = true;
        try
        {
            FindQuery = string.Empty;
        }
        finally
        {
            _syncingSearchQuery = false;
        }
        _searchMatches.Clear();
        _activeSearchMatchIndex = -1;
        SearchStatusLabel = "0 of 0";
    }

    public override Task<SearchSummary> FindAsync(SearchQuery query, CancellationToken ct = default)
    {
        RunSearch(query);
        return Task.FromResult(CurrentSearchSummary);
    }

    public override Task<int> ReplaceAsync(SearchQuery query, string replacement, bool replaceAll, CancellationToken ct = default)
    {
        var effective = query with { UseRegex = false };
        ReplaceText = replacement ?? string.Empty;
        if (replaceAll)
        {
            return Task.FromResult(ReplaceAllMatches(effective));
        }

        if (_searchMatches.Count == 0 || _lastSearchQuery != effective) RunSearch(effective);
        if (_searchMatches.Count == 0) return Task.FromResult(0);
        return Task.FromResult(ReplaceCurrentMatch(effective) ? 1 : 0);
    }

    [RelayCommand]
    private void ReplaceCurrent() => ReplaceCurrentMatch();

    [RelayCommand]
    private void ReplaceAll() => ReplaceAllMatches();

    public void ReplaceCurrentMatch(string? query = null)
        => ReplaceCurrentMatch(string.IsNullOrWhiteSpace(query) ? _lastSearchQuery : new SearchQuery(query));

    public bool ReplaceCurrentMatch(SearchQuery query)
    {
        var effective = query with { UseRegex = false };
        if (string.IsNullOrWhiteSpace(effective.Query)) return false;

        if (_searchMatches.Count == 0 || _lastSearchQuery != effective)
        {
            RunSearch(effective);
            if (_searchMatches.Count == 0) return false;
        }

        int matchIdx = Math.Clamp(_activeSearchMatchIndex, 0, _searchMatches.Count - 1);
        var match = _searchMatches[matchIdx];
        if (match.SheetIndex < 0 || match.SheetIndex >= Sheets.Count) return false;

        var sheet = Sheets[match.SheetIndex];
        if (match.RowIndex < 0 || match.RowIndex >= sheet.Rows.Count) return false;

        var row = sheet.Rows[match.RowIndex];
        if (!TextReplaceUtility.TryReplaceFirst(row[match.ColumnIndex], effective, ReplaceText, out string updated, out _))
        {
            return false;
        }

        PushUndoSnapshot();
        _suppressCellEditUndo = true;
        try
        {
            row[match.ColumnIndex] = updated;
        }
        finally
        {
            _suppressCellEditUndo = false;
        }

        IsDirty = true;
        NotifyUndoRedo();
        UpdateMetadataBadges();
        RunSearch(effective);
        return true;
    }

    public int ReplaceAllMatches(string? query = null)
        => ReplaceAllMatches(string.IsNullOrWhiteSpace(query) ? _lastSearchQuery : new SearchQuery(query));

    public int ReplaceAllMatches(SearchQuery query)
    {
        var effective = query with { UseRegex = false };
        if (string.IsNullOrWhiteSpace(effective.Query)) return 0;

        int totalReplaced = 0;
        bool pushedUndo = false;
        _suppressCellEditUndo = true;
        try
        {
            foreach (var sheet in Sheets)
            {
                for (int r = 0; r < sheet.Rows.Count; r++)
                {
                    var row = sheet.Rows[r];
                    for (int c = 0; c < sheet.ColumnCount; c++)
                    {
                        string updated = TextReplaceUtility.ReplaceAll(row[c], effective, ReplaceText, out int count, out _);
                        if (count > 0)
                        {
                            if (!pushedUndo)
                            {
                                PushUndoSnapshot();
                                pushedUndo = true;
                            }
                            row[c] = updated;
                            totalReplaced += count;
                        }
                    }
                }
            }
        }
        finally
        {
            _suppressCellEditUndo = false;
        }

        if (totalReplaced > 0)
        {
            IsDirty = true;
            NotifyUndoRedo();
            UpdateMetadataBadges();
            RunSearch(effective);
        }

        return totalReplaced;
    }

    private void JumpToActiveMatch()
    {
        if (_activeSearchMatchIndex < 0 || _activeSearchMatchIndex >= _searchMatches.Count) return;
        var match = _searchMatches[_activeSearchMatchIndex];
        if (match.SheetIndex >= 0 && match.SheetIndex < Sheets.Count && !ReferenceEquals(ActiveSheet, Sheets[match.SheetIndex]))
        {
            SelectSheet(Sheets[match.SheetIndex]);
        }
        SelectedRowIndex = match.RowIndex;
        SelectedColumnIndex = match.ColumnIndex;
        if (ActiveSheet is not null && match.RowIndex >= 0 && match.RowIndex < ActiveSheet.Rows.Count)
        {
            SelectedRow = ActiveSheet.Rows[match.RowIndex];
        }
        RequestScrollToCell?.Invoke(match.RowIndex, match.ColumnIndex);
        SearchStatusLabel = $"{_activeSearchMatchIndex + 1} of {_searchMatches.Count}";
    }

    public override void Undo()
    {
        if (_undoStack.Count == 0) return;
        int sheetIdx = ActiveSheet is not null ? Math.Max(0, Sheets.IndexOf(ActiveSheet)) : 0;
        _redoStack.Push(BuildWorkbookData());
        var prev = _undoStack.Pop();
        ApplyWorkbookData(prev, sheetIdx);
        IsDirty = _undoStack.Count > 0;
        NotifyUndoRedo();
        UpdateMetadataBadges();
        RequestRebuildColumns?.Invoke();
    }

    public override void Redo()
    {
        if (_redoStack.Count == 0) return;
        int sheetIdx = ActiveSheet is not null ? Math.Max(0, Sheets.IndexOf(ActiveSheet)) : 0;
        _undoStack.Push(BuildWorkbookData());
        var next = _redoStack.Pop();
        ApplyWorkbookData(next, sheetIdx);
        IsDirty = true;
        NotifyUndoRedo();
        UpdateMetadataBadges();
        RequestRebuildColumns?.Invoke();
    }

    public override async Task SaveAsync(string? targetPath = null, CancellationToken ct = default)
    {
        string resolved = string.IsNullOrWhiteSpace(targetPath) ? OriginalFilePath : targetPath;
        var wb = BuildWorkbookData();
        await SpreadsheetService.SaveAtomicAsync(OriginalFilePath, resolved, wb, ct);
        _originalPackageBytes = wb.OriginalPackageBytes;
        int activeIdx = ActiveSheet is not null ? Math.Max(0, Sheets.IndexOf(ActiveSheet)) : 0;
        int prevRow = SelectedRowIndex;
        int prevCol = SelectedColumnIndex;
        var refreshed = await SpreadsheetService.LoadAsync(resolved, ct);
        ApplyWorkbookData(refreshed, activeIdx);
        SelectedRowIndex = Math.Clamp(prevRow, -1, (ActiveSheet?.Rows.Count ?? 0) - 1);
        SelectedColumnIndex = Math.Clamp(prevCol, 0, Math.Max(0, (ActiveSheet?.ColumnCount ?? 1) - 1));
        OriginalFilePath = resolved;
        WorkingFilePath = resolved;
        _undoStack.Clear();
        _redoStack.Clear();
        IsDirty = false;
        NotifyUndoRedo();
        RefreshFileMetadata();
        UpdateMetadataBadges();
    }

    public override async Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default)
    {
        switch (format)
        {
            case ExportFormat.Pdf:
                await ExportToPdfAsync(targetPath, ct);
                return new ExportResult(true, targetPath, "Exported PDF");
            case ExportFormat.Xlsx:
            case ExportFormat.Ods:
            case ExportFormat.Csv:
            case ExportFormat.Tsv:
                await SpreadsheetService.SaveAtomicAsync(OriginalFilePath, targetPath, BuildWorkbookData(), ct);
                return new ExportResult(true, targetPath, $"Exported {format}");
            default:
                return await base.ExportAsync(format, targetPath, ct);
        }
    }

    public async Task ExportToPdfAsync(string targetPdfPath, CancellationToken ct = default)
    {
        await PdfFormatExporter.ExportSpreadsheetAsync(BuildWorkbookData(), targetPdfPath, ct);
    }

    public override IPrintableDocument? GetPrintableDocument()
    {
        var workbook = BuildWorkbookData();
        return new PdfStudio.App.Services.PdfExportBackedPrintableDocument(
            DisplayName,
            (path, ct) => PdfFormatExporter.ExportSpreadsheetAsync(workbook, path, ct));
    }

    public override DocumentTabViewModel? CreateDuplicate(string copyPath, Func<string, string>? createTempFilePath = null)
    {
        var copy = new SpreadsheetWorkspaceViewModel(copyPath) { IsLoaded = true };
        copy.LoadFromWorkbook(BuildWorkbookData());
        copy.IsDirty = true;
        return copy;
    }

    public void UpdateMetadataBadges()
    {
        int rows = ActiveSheet?.Rows.Count ?? 0;
        int cols = ActiveSheet?.ColumnCount ?? 0;
        string sheetName = ActiveSheet?.Name ?? "Sheet1";

        MicroMetadataBadge = string.Equals(FormatBadgeText, "XLSX", StringComparison.Ordinal)
            ? $"{Sheets.Count} {(Sheets.Count == 1 ? "sheet" : "sheets")}"
            : $"{rows} rows";

        string cellCoord = SelectedRowIndex >= 0
            ? $" • {SpreadsheetService.GetCellReference(SelectedRowIndex, Math.Max(0, SelectedColumnIndex))}"
            : string.Empty;

        ContextStatusText = $"{sheetName} • {rows} rows × {cols} cols{cellCoord}";
        OnPropertyChanged(nameof(StatusSnapshot));
        OnPropertyChanged(nameof(NavigationOutline));
    }

    private void NotifyUndoRedo()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }
}
