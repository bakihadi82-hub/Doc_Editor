using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [RelayCommand]
    private void BeginPageJump()
    {
        if (!HasOpenDocument) return;
        PageJumpInput = CurrentPage.ToString(CultureInfo.InvariantCulture);
        IsPageJumpEditing = true;
        RequestFocusPageJumpBox?.Invoke();
    }

    [RelayCommand]
    private void CommitPageJump()
    {
        IsPageJumpEditing = false;
        if (!HasOpenDocument) return;
        if (int.TryParse(PageJumpInput?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int targetPage))
        {
            int clamped = Math.Clamp(targetPage, 1, TotalPages);
            CurrentPage = clamped;
            RequestScrollToPage?.Invoke(clamped - 1);
        }
    }

    [RelayCommand] private void CancelPageJump() => IsPageJumpEditing = false;

    public void SetCurrentPageFromScroll(int oneBasedPage)
    {
        int clamped = Math.Clamp(oneBasedPage, 1, Math.Max(1, TotalPages));
        if (clamped == CurrentPage) return;

        _suppressPageScrollEvent = true;
        try { CurrentPage = clamped; }
        finally { _suppressPageScrollEvent = false; }
    }

    [RelayCommand]
    private void PreviousPage()
    {
        if (CurrentPage > 1) CurrentPage--;
    }

    [RelayCommand]
    private void NextPage()
    {
        if (CurrentPage < TotalPages) CurrentPage++;
    }

    [RelayCommand]
    private void PageDownViewport()
    {
        if (RequestScrollViewportByFraction is not null) RequestScrollViewportByFraction.Invoke(0.85);
        else NextPage();
    }

    [RelayCommand]
    private void PageUpViewport()
    {
        if (RequestScrollViewportByFraction is not null) RequestScrollViewportByFraction.Invoke(-0.85);
        else PreviousPage();
    }

    [RelayCommand]
    private void FirstPage()
    {
        if (HasOpenDocument) CurrentPage = 1;
    }

    [RelayCommand]
    private void LastPage()
    {
        if (HasOpenDocument) CurrentPage = TotalPages;
    }

    [RelayCommand]
    private void SelectPage(PdfPageInfo? page)
    {
        if (page is null) return;
        int target = page.PageIndex + 1;
        if (CurrentPage != target) CurrentPage = target;
        else RequestScrollToPage?.Invoke(page.PageIndex);
    }

    [RelayCommand]
    private void SelectThumbnail(PageThumbnailViewModel? thumb)
    {
        if (thumb is not null) SelectPage(thumb.PageInfo);
    }

    [RelayCommand]
    private void SelectOutlineNode(PdfOutlineNode? node)
    {
        if (node?.TargetPageIndex is int pageIndex && pageIndex >= 0 && pageIndex < Pages.Count)
        {
            int target = pageIndex + 1;
            if (CurrentPage != target) CurrentPage = target;
            else RequestScrollToPage?.Invoke(pageIndex);
        }
    }

    [RelayCommand]
    private void ToggleSearchBar()
    {
        IsSearchBarOpen = !IsSearchBarOpen;
        if (IsSearchBarOpen) RequestFocusSearchBox?.Invoke();
        else ClearSearchState();
    }

    [RelayCommand]
    private void OpenSearchBar()
    {
        IsSearchBarOpen = true;
        RequestFocusSearchBox?.Invoke();
    }

    [RelayCommand]
    private void OpenReplaceBar()
    {
        IsSearchBarOpen = true;
        IsReplaceBarVisible = CanReplaceActiveWorkspace;
        RequestFocusSearchBox?.Invoke();
    }

    [RelayCommand]
    private void ToggleReplaceRow() => IsReplaceBarVisible = !IsReplaceBarVisible && CanReplaceActiveWorkspace;

    [RelayCommand]
    private void CloseSearchBar()
    {
        IsSearchBarOpen = false;
        IsReplaceBarVisible = false;
        ClearSearchState();
    }

    [RelayCommand]
    private void NextSearchMatch()
    {
        if (ActiveTab is not null && ActiveTab is not PdfWorkspaceViewModel)
        {
            ActiveTab.NextSearchMatch();
            ApplyWorkspaceSearchSummary(ActiveTab.CurrentSearchSummary);
            return;
        }

        if (_searchMatches.Count == 0) return;
        ActiveSearchMatchIndex = (ActiveSearchMatchIndex + 1) % _searchMatches.Count;
        FocusActiveSearchMatch();
    }

    [RelayCommand]
    private void PreviousSearchMatch()
    {
        if (ActiveTab is not null && ActiveTab is not PdfWorkspaceViewModel)
        {
            ActiveTab.PreviousSearchMatch();
            ApplyWorkspaceSearchSummary(ActiveTab.CurrentSearchSummary);
            return;
        }

        if (_searchMatches.Count == 0) return;
        ActiveSearchMatchIndex = (ActiveSearchMatchIndex - 1 + _searchMatches.Count) % _searchMatches.Count;
        FocusActiveSearchMatch();
    }

    [RelayCommand]
    private void SelectSearchResult(SearchResultItem? item)
    {
        if (item is null) return;
        if (ActivePdfTab is not null && item.MatchIndex >= 0 && item.MatchIndex < _searchMatches.Count)
        {
            ActiveSearchMatchIndex = item.MatchIndex;
            FocusActiveSearchMatch();
        }
        else if (ActiveTab is not null && ActiveTab is not PdfWorkspaceViewModel)
        {
            int target = item.MatchIndex;
            int guard = 0;
            while (ActiveTab.CurrentSearchSummary.ActiveMatchIndex != target && guard++ < TotalSearchMatches + 1)
            {
                ActiveTab.NextSearchMatch();
            }
            ApplyWorkspaceSearchSummary(ActiveTab.CurrentSearchSummary);
        }
    }

    [RelayCommand]
    private async Task ReplaceCurrentMatchAsync()
    {
        if (ActiveTab is null || !CanReplaceActiveWorkspace || string.IsNullOrEmpty(SearchQuery)) return;
        int replaced = await ActiveTab.ReplaceAsync(new SearchQuery(SearchQuery), ReplaceQuery, replaceAll: false);
        ApplyWorkspaceSearchSummary(ActiveTab.CurrentSearchSummary);
        RebuildNonPdfSearchResults();
        HasUnsavedChanges = ActiveTab.IsDirty;
        if (replaced > 0) ShowToast($"Replaced {replaced} match");
    }

    [RelayCommand]
    private async Task ReplaceAllMatchesAsync()
    {
        if (ActiveTab is null || !CanReplaceActiveWorkspace || string.IsNullOrEmpty(SearchQuery)) return;
        int replaced = await ActiveTab.ReplaceAsync(new SearchQuery(SearchQuery), ReplaceQuery, replaceAll: true);
        ApplyWorkspaceSearchSummary(ActiveTab.CurrentSearchSummary);
        RebuildNonPdfSearchResults();
        HasUnsavedChanges = ActiveTab.IsDirty;
        ShowToast(replaced == 1 ? "Replaced 1 match" : $"Replaced {replaced} matches");
    }

    public async Task RunSearchAsync(string query)
    {
        if (ActiveTab is not null && ActiveTab is not PdfWorkspaceViewModel)
        {
            var summary = await ActiveTab.FindAsync(new SearchQuery(query));
            ApplyWorkspaceSearchSummary(summary);
            RebuildNonPdfSearchResults();
            return;
        }

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;

        _searchMatches.Clear();
        SearchResultItems.Clear();
        OnPropertyChanged(nameof(HasSearchResultItems));
        ActiveSearchMatchIndex = -1;
        TotalSearchMatches = 0;

        if (!HasOpenDocument || !IsPdfWorkspaceActive || string.IsNullOrWhiteSpace(query))
        {
            RequestInvalidateCanvas?.Invoke();
            return;
        }

        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var ct = cts.Token;

        try
        {
            var found = new List<PdfTextMatch>();
            for (int i = 0; i < Pages.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var page = Pages[i];
                if (page.IsBlankPage) continue;
                var pageMatches = await _renderEngine.FindTextAsync(page.EffectiveSourcePageIndex, query, matchCase: false, ct);
                foreach (var match in pageMatches)
                {
                    found.Add(match with { PageIndex = page.PageIndex });
                }
            }

            if (ct.IsCancellationRequested) return;

            _searchMatches.AddRange(found);
            for (int i = 0; i < found.Count; i++)
            {
                SearchResultItems.Add(new SearchResultItem(
                    query,
                    $"Page {found[i].PageIndex + 1}",
                    i,
                    found[i].PageIndex));
            }
            OnPropertyChanged(nameof(HasSearchResultItems));
            TotalSearchMatches = _searchMatches.Count;
            ActiveSearchMatchIndex = _searchMatches.Count > 0 ? 0 : -1;

            if (ActiveSearchMatch is not null) FocusActiveSearchMatch();
            else RequestInvalidateCanvas?.Invoke();
        }
        catch (OperationCanceledException)
        {
            // Superseded
        }
        catch (Exception ex)
        {
            Services.CrashLogger.LogException(ex, "MainWindowViewModel.RunSearchAsync");
            StatusMessage = "Search failed";
        }
    }

    private void RebuildNonPdfSearchResults()
    {
        SearchResultItems.Clear();
        if (ActiveTab is RichDocWorkspaceViewModel doc)
        {
            for (int i = 0; i < doc.SearchMatches.Count; i++)
            {
                var b = doc.SearchMatches[i];
                string snippet = b.Kind == Core.Formats.RichDocBlockKind.Table ? "(Table match)" : b.Text;
                SearchResultItems.Add(new SearchResultItem(snippet.Length > 60 ? snippet[..60] + "…" : snippet, $"Block {doc.Blocks.IndexOf(b) + 1}", i));
            }
        }
        else if (ActiveTab is SpreadsheetWorkspaceViewModel sheet)
        {
            for (int i = 0; i < sheet.SearchMatches.Count; i++)
            {
                var m = sheet.SearchMatches[i];
                string sheetName = m.SheetIndex < sheet.Sheets.Count ? sheet.Sheets[m.SheetIndex].Name : "Sheet";
                string coord = Core.Formats.SpreadsheetService.GetCellReference(m.RowIndex, m.ColumnIndex);
                string val = m.SheetIndex < sheet.Sheets.Count && m.RowIndex < sheet.Sheets[m.SheetIndex].Rows.Count
                    ? sheet.Sheets[m.SheetIndex].Rows[m.RowIndex][m.ColumnIndex]
                    : string.Empty;
                SearchResultItems.Add(new SearchResultItem(val, $"{sheetName}!{coord}", i));
            }
        }
        else if (ActiveTab is MarkdownTextWorkspaceViewModel md)
        {
            for (int i = 0; i < md.SearchMatches.Count; i++)
            {
                var (offset, length) = md.SearchMatches[i];
                int line = 1;
                for (int c = 0; c < Math.Min(offset, md.TextContent.Length); c++)
                {
                    if (md.TextContent[c] == '\n') line++;
                }
                string hit = offset + length <= md.TextContent.Length ? md.TextContent.Substring(offset, length) : SearchQuery;
                SearchResultItems.Add(new SearchResultItem(hit, $"Line {line}", i));
            }
        }
        OnPropertyChanged(nameof(HasSearchResultItems));
    }

    private void FocusActiveSearchMatch()
    {
        if (ActiveSearchMatch is { } match)
        {
            SetCurrentPageFromScroll(match.PageIndex + 1);
            if (RequestScrollToMatch is not null) RequestScrollToMatch.Invoke(match);
            else RequestScrollToPage?.Invoke(match.PageIndex);
        }
        RequestInvalidateCanvas?.Invoke();
    }

    private void ClearSearchState()
    {
        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = null;
        _searchMatches.Clear();
        SearchResultItems.Clear();
        OnPropertyChanged(nameof(HasSearchResultItems));
        ActiveSearchMatchIndex = -1;
        TotalSearchMatches = 0;
        if (ActiveTab is not null && ActiveTab is not PdfWorkspaceViewModel)
        {
            ActiveTab.ClearSearch();
        }
        RequestInvalidateCanvas?.Invoke();
    }

    private void ApplyWorkspaceSearchSummary(SearchSummary summary)
    {
        TotalSearchMatches = summary.TotalMatches;
        ActiveSearchMatchIndex = summary.ActiveMatchIndex;
    }
}
