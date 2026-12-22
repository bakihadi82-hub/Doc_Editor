using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.ViewModels;

public sealed partial class RichDocWorkspaceViewModel
{
    partial void OnFindQueryChanged(string value)
    {
        if (!_syncingSearchQuery) RunSearch(value);
    }

    public void RunSearch(string query)
    {
        string normalized = query ?? string.Empty;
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
                            int idx = cellText.IndexOf(normalized, StringComparison.OrdinalIgnoreCase);
                            while (idx >= 0)
                            {
                                _detailedMatches.Add(new FlowSearchMatch(bIdx, idx, normalized.Length, r, c));
                                if (!addedBlock && bIdx < Blocks.Count) { _searchMatches.Add(Blocks[bIdx]); addedBlock = true; }
                                idx = cellText.IndexOf(normalized, idx + Math.Max(1, normalized.Length), StringComparison.OrdinalIgnoreCase);
                            }
                        }
                    }
                }
                else if (blk is FlowParagraphBlock p)
                {
                    string text = p.PlainText;
                    int idx = text.IndexOf(normalized, StringComparison.OrdinalIgnoreCase);
                    bool addedBlock = false;
                    while (idx >= 0)
                    {
                        _detailedMatches.Add(new FlowSearchMatch(bIdx, idx, normalized.Length));
                        if (!addedBlock && bIdx < Blocks.Count) { _searchMatches.Add(Blocks[bIdx]); addedBlock = true; }
                        idx = text.IndexOf(normalized, idx + Math.Max(1, normalized.Length), StringComparison.OrdinalIgnoreCase);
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
        RunSearch(query.Query);
        return Task.FromResult(CurrentSearchSummary);
    }

    public override Task<int> ReplaceAsync(SearchQuery query, string replacement, bool replaceAll, CancellationToken ct = default)
    {
        ReplaceText = replacement ?? string.Empty;
        if (replaceAll) return Task.FromResult(ReplaceAllMatches(query.Query));
        if (_searchMatches.Count == 0) RunSearch(query.Query);
        if (_searchMatches.Count == 0) return Task.FromResult(0);
        ReplaceCurrentMatch(query.Query);
        return Task.FromResult(1);
    }

    [RelayCommand] private void ReplaceCurrent() => ReplaceCurrentMatch();
    [RelayCommand] private void ReplaceAll() => ReplaceAllMatches();

    public void ReplaceCurrentMatch(string? query = null)
    {
        string q = string.IsNullOrWhiteSpace(query) ? FindQuery : query;
        if (string.IsNullOrWhiteSpace(q)) return;
        if (_searchMatches.Count == 0) { RunSearch(q); if (_searchMatches.Count == 0) return; }

        int mIdx = Math.Clamp(_activeMatchIndex, 0, _searchMatches.Count - 1);
        var target = _searchMatches[mIdx];
        int bIdx = Blocks.IndexOf(target);
        if (bIdx < 0) return;

        bool replaced = false;
        RecordUndo(FlowTransactionKind.BulkReplace, Selection.Active, true);
        if (Document.Blocks[bIdx] is FlowTableBlock tbl)
        {
            foreach (var row in tbl.Rows)
            {
                foreach (var cell in row.Cells)
                {
                    if (TextReplaceUtility.TryReplaceFirst(cell.Text, q, ReplaceText, out string updated))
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
                 TextReplaceUtility.TryReplaceFirst(p.PlainText, q, ReplaceText, out string updated))
        {
            p.PlainText = updated;
            replaced = true;
        }

        if (replaced)
        {
            SyncSingleBlockAdapter(bIdx);
            CommitMutation();
            RunSearch(q);
        }
    }

    public int ReplaceAllMatches(string? query = null)
    {
        string q = string.IsNullOrWhiteSpace(query) ? FindQuery : query;
        if (string.IsNullOrWhiteSpace(q)) return 0;

        int total = 0;
        bool pushed = false;
        for (int bIdx = 0; bIdx < Document.Blocks.Count; bIdx++)
        {
            if (Document.Blocks[bIdx] is FlowTableBlock tbl)
            {
                foreach (var row in tbl.Rows)
                {
                    foreach (var cell in row.Cells)
                    {
                        string updated = TextReplaceUtility.ReplaceAll(cell.Text, q, ReplaceText, out int count);
                        if (count > 0)
                        {
                            if (!pushed) { RecordUndo(FlowTransactionKind.BulkReplace, Selection.Active, true); pushed = true; }
                            cell.Text = updated;
                            total += count;
                        }
                    }
                }
                if (pushed) SyncSingleBlockAdapter(bIdx);
            }
            else if (Document.Blocks[bIdx] is FlowParagraphBlock p)
            {
                string updated = TextReplaceUtility.ReplaceAll(p.PlainText, q, ReplaceText, out int count);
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
            RunSearch(q);
        }
        return total;
    }
}
