using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.ViewModels;

public sealed partial class RichDocWorkspaceViewModel
{
    private SearchQuery _lastSearchQuery = new(string.Empty);

    partial void OnFindQueryChanged(string value)
    {
        if (!_syncingSearchQuery) RunSearch(value);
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
            try { FindQuery = normalized; }
            finally { _syncingSearchQuery = false; }
        }

        _searchMatches.Clear();
        _detailedMatches.Clear();
        _activeMatchIndex = -1;

        if (!string.IsNullOrWhiteSpace(normalized))
        {
            for (int bIdx = 0; bIdx < Document.Blocks.Count; bIdx++)
            {
                var blk = Document.Blocks[bIdx];
                if (blk is FlowTableBlock tbl)
                {
                    bool addedBlock = false;
                    for (int r = 0; r < tbl.Rows.Count; r++)
                    {
                        for (int c = 0; c < tbl.Rows[r].Cells.Count; c++)
                        {
                            string cellText = tbl.Rows[r].Cells[c].Text;
                            foreach (var (offset, length) in TextReplaceUtility.FindAllMatches(cellText, effective, out _))
                            {
                                _detailedMatches.Add(new FlowSearchMatch(bIdx, offset, length, r, c));
                                if (!addedBlock && bIdx < Blocks.Count) { _searchMatches.Add(Blocks[bIdx]); addedBlock = true; }
                            }
                        }
                    }
                }
                else if (blk is FlowParagraphBlock p)
                {
                    string text = p.PlainText;
                    bool addedBlock = false;
                    foreach (var (offset, length) in TextReplaceUtility.FindAllMatches(text, effective, out _))
                    {
                        _detailedMatches.Add(new FlowSearchMatch(bIdx, offset, length));
                        if (!addedBlock && bIdx < Blocks.Count) { _searchMatches.Add(Blocks[bIdx]); addedBlock = true; }
                    }
                }
            }
        }

        if (_searchMatches.Count > 0)
        {
            _activeMatchIndex = 0;
            FocusMatch(_detailedMatches[0]);
        }
        SearchStatusLabel = _searchMatches.Count > 0 ? $"1 of {_searchMatches.Count}" : "0 of 0";
        RequestInvalidateCanvas?.Invoke();
    }

    private void FocusMatch(FlowSearchMatch match)
    {
        if (match.BlockIndex >= 0 && match.BlockIndex < Blocks.Count)
            SelectedBlock = Blocks[match.BlockIndex];
        var start = new FlowPosition(match.BlockIndex, match.StartOffset, match.TableRow, match.TableCol);
        var end = new FlowPosition(match.BlockIndex, match.StartOffset + match.Length, match.TableRow, match.TableCol);
        Selection = new FlowSelection(start, end);
        RequestEnsurePositionVisible?.Invoke(start);
    }

    public override void NextSearchMatch()
    {
        if (_searchMatches.Count == 0) return;
        _activeMatchIndex = (_activeMatchIndex + 1) % _searchMatches.Count;
        if (_activeMatchIndex < _detailedMatches.Count) FocusMatch(_detailedMatches[_activeMatchIndex]);
        SearchStatusLabel = $"{_activeMatchIndex + 1} of {_searchMatches.Count}";
    }

    public override void PreviousSearchMatch()
    {
        if (_searchMatches.Count == 0) return;
        _activeMatchIndex = (_activeMatchIndex - 1 + _searchMatches.Count) % _searchMatches.Count;
        if (_activeMatchIndex < _detailedMatches.Count) FocusMatch(_detailedMatches[_activeMatchIndex]);
        SearchStatusLabel = $"{_activeMatchIndex + 1} of {_searchMatches.Count}";
    }

    public override void ClearSearch()
    {
        _syncingSearchQuery = true;
        try { FindQuery = string.Empty; }
        finally { _syncingSearchQuery = false; }
        _searchMatches.Clear();
        _detailedMatches.Clear();
        _activeMatchIndex = -1;
        SearchStatusLabel = "0 of 0";
        RequestInvalidateCanvas?.Invoke();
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
        if (replaceAll) return Task.FromResult(ReplaceAllMatches(effective));
        if (_searchMatches.Count == 0 || _lastSearchQuery != effective) RunSearch(effective);
        if (_searchMatches.Count == 0) return Task.FromResult(0);
        return Task.FromResult(ReplaceCurrentMatch(effective) ? 1 : 0);
    }

    [RelayCommand] private void ReplaceCurrent() => ReplaceCurrentMatch();
    [RelayCommand] private void ReplaceAll() => ReplaceAllMatches();

    public void ReplaceCurrentMatch(string? query = null)
        => ReplaceCurrentMatch(string.IsNullOrWhiteSpace(query) ? _lastSearchQuery : new SearchQuery(query));

    public bool ReplaceCurrentMatch(SearchQuery query)
    {
        var effective = query with { UseRegex = false };
        if (string.IsNullOrWhiteSpace(effective.Query)) return false;
        if (_searchMatches.Count == 0 || _lastSearchQuery != effective) { RunSearch(effective); if (_searchMatches.Count == 0) return false; }

        int mIdx = Math.Clamp(_activeMatchIndex, 0, _searchMatches.Count - 1);
        var target = _searchMatches[mIdx];
        int bIdx = Blocks.IndexOf(target);
        if (bIdx < 0) return false;

        bool replaced = false;
        RecordUndo(FlowTransactionKind.BulkReplace, Selection.Active, true);
        if (Document.Blocks[bIdx] is FlowTableBlock tbl)
        {
            foreach (var row in tbl.Rows)
            {
                foreach (var cell in row.Cells)
                {
                    if (TextReplaceUtility.TryReplaceFirst(cell.Text, effective, ReplaceText, out string updated, out _))
                    {
                        cell.Text = updated;
                        replaced = true;
                        break;
                    }
                }
                if (replaced) break;
            }
        }
        else if (Document.Blocks[bIdx] is FlowParagraphBlock p &&
                 TextReplaceUtility.TryReplaceFirst(p.PlainText, effective, ReplaceText, out string updated, out _))
        {
            p.PlainText = updated;
            replaced = true;
        }

        if (replaced)
        {
            SyncSingleBlockAdapter(bIdx);
            CommitMutation();
            RunSearch(effective);
        }
        return replaced;
    }

    public int ReplaceAllMatches(string? query = null)
        => ReplaceAllMatches(string.IsNullOrWhiteSpace(query) ? _lastSearchQuery : new SearchQuery(query));

    public int ReplaceAllMatches(SearchQuery query)
    {
        var effective = query with { UseRegex = false };
        if (string.IsNullOrWhiteSpace(effective.Query)) return 0;

        int total = 0;
        bool pushed = false;
        for (int bIdx = 0; bIdx < Document.Blocks.Count; bIdx++)
        {
            if (Document.Blocks[bIdx] is FlowTableBlock tbl)
            {
                bool blockChanged = false;
                foreach (var row in tbl.Rows)
                {
                    foreach (var cell in row.Cells)
                    {
                        string updated = TextReplaceUtility.ReplaceAll(cell.Text, effective, ReplaceText, out int count, out _);
                        if (count > 0)
                        {
                            if (!pushed) { RecordUndo(FlowTransactionKind.BulkReplace, Selection.Active, true); pushed = true; }
                            cell.Text = updated;
                            total += count;
                            blockChanged = true;
                        }
                    }
                }
                if (blockChanged) SyncSingleBlockAdapter(bIdx);
            }
            else if (Document.Blocks[bIdx] is FlowParagraphBlock p)
            {
                string updated = TextReplaceUtility.ReplaceAll(p.PlainText, effective, ReplaceText, out int count, out _);
                if (count > 0)
                {
                    if (!pushed) { RecordUndo(FlowTransactionKind.BulkReplace, Selection.Active, true); pushed = true; }
                    p.PlainText = updated;
                    SyncSingleBlockAdapter(bIdx);
                    total += count;
                }
            }
        }

        if (total > 0)
        {
            CommitMutation();
            RunSearch(effective);
        }
        return total;
    }
}
