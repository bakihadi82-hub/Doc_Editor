using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public sealed record ClosedTabRecord(string FilePath, DocumentFormatKind FormatKind, bool WasPinned);

public sealed partial class MainWindowViewModel
{
    private readonly Stack<ClosedTabRecord> _closedTabHistory = new();
    private int _untitledCounter = 1;

    [ObservableProperty] private bool _isAllTabsDropdownOpen;
    [ObservableProperty] private string _tabSearchQuery = string.Empty;
    [ObservableProperty] private bool _isNewTabMenuOpen;

    public ObservableCollection<DocumentTabViewModel> FilteredOpenTabs { get; } = [];

    public event Action? RequestFocusTabSearchBox;

    partial void OnTabSearchQueryChanged(string value) => RefreshFilteredOpenTabs();

    public void RefreshFilteredOpenTabs()
    {
        FilteredOpenTabs.Clear();
        string q = TabSearchQuery.Trim();
        foreach (var tab in OpenTabs)
        {
            if (string.IsNullOrEmpty(q) ||
                tab.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                tab.OriginalFilePath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                tab.FormatBadgeText.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                FilteredOpenTabs.Add(tab);
            }
        }
    }

    private void RecordClosedTab(DocumentTabViewModel tab)
    {
        if (!string.IsNullOrWhiteSpace(tab.OriginalFilePath) && File.Exists(tab.OriginalFilePath))
        {
            _closedTabHistory.Push(new ClosedTabRecord(tab.OriginalFilePath, tab.FormatKind, tab.IsPinned));
        }
    }

    [RelayCommand]
    private void ToggleAllTabsDropdown()
    {
        RefreshFilteredOpenTabs();
        IsAllTabsDropdownOpen = !IsAllTabsDropdownOpen;
        if (IsAllTabsDropdownOpen)
        {
            TabSearchQuery = string.Empty;
            RequestFocusTabSearchBox?.Invoke();
        }
    }

    [RelayCommand]
    private async Task SelectTabFromDropdownAsync(DocumentTabViewModel? tab)
    {
        IsAllTabsDropdownOpen = false;
        if (tab is not null) await ActivateTabAsync(tab);
    }

    [RelayCommand]
    private void ToggleNewTabMenu() => IsNewTabMenuOpen = !IsNewTabMenuOpen;

    [RelayCommand]
    private async Task NewMarkdownDocumentAsync()
    {
        IsNewTabMenuOpen = false;
        IsBackstageOpen = false;
        string name = $"Untitled-{_untitledCounter++}.md";
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name);
        var tab = new MarkdownTextWorkspaceViewModel(path);
        tab.SetInitialText($"# {Path.GetFileNameWithoutExtension(name)}\n\nStart writing Markdown here...\n");
        tab.IsLoaded = true;
        OpenTabs.Add(tab);
        RefreshFilteredOpenTabs();
        await ActivateTabAsync(tab);
    }

    [RelayCommand]
    private async Task NewSpreadsheetDocumentAsync()
    {
        IsNewTabMenuOpen = false;
        IsBackstageOpen = false;
        string name = $"Sheet-{_untitledCounter++}.xlsx";
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name);
        var wb = new SpreadsheetWorkbookData();
        var sheet = new SpreadsheetSheetData { Name = "Sheet1" };
        for (int r = 0; r < 25; r++)
        {
            sheet.Rows.Add(Enumerable.Repeat(string.Empty, 10).ToList());
        }
        wb.Sheets.Add(sheet);
        var tab = new SpreadsheetWorkspaceViewModel(path);
        tab.LoadFromWorkbook(wb);
        tab.IsLoaded = true;
        OpenTabs.Add(tab);
        RefreshFilteredOpenTabs();
        await ActivateTabAsync(tab);
    }

    [RelayCommand]
    private async Task NewRichDocumentAsync()
    {
        IsNewTabMenuOpen = false;
        IsBackstageOpen = false;
        string name = $"Document-{_untitledCounter++}.docx";
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name);
        var model = new RichDocModel();
        model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading1, Text = "Untitled Document", IsBold = true });
        model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = string.Empty });
        var tab = new RichDocWorkspaceViewModel(path);
        tab.LoadFromModel(model);
        tab.IsLoaded = true;
        OpenTabs.Add(tab);
        RefreshFilteredOpenTabs();
        await ActivateTabAsync(tab);
    }

    [RelayCommand]
    private async Task ReopenClosedTabAsync()
    {
        while (_closedTabHistory.Count > 0)
        {
            var closed = _closedTabHistory.Pop();
            if (!File.Exists(closed.FilePath)) continue;
            await LoadFileAsync(closed.FilePath);
            if (ActiveTab is not null && closed.WasPinned) TogglePinTab(ActiveTab);
            return;
        }
        ShowToast("No recently closed tabs");
    }

    [RelayCommand]
    private void TogglePinTab(DocumentTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is null) return;

        tab.IsPinned = !tab.IsPinned;
        int currentIdx = OpenTabs.IndexOf(tab);
        if (currentIdx >= 0)
        {
            int targetIdx = tab.IsPinned
                ? OpenTabs.TakeWhile(t => t.IsPinned && !ReferenceEquals(t, tab)).Count()
                : OpenTabs.Count(t => t.IsPinned);
            targetIdx = Math.Clamp(targetIdx, 0, OpenTabs.Count - 1);
            if (targetIdx != currentIdx) OpenTabs.Move(currentIdx, targetIdx);
        }
        RefreshFilteredOpenTabs();
    }

    [RelayCommand]
    private async Task DuplicateTabAsync(DocumentTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is null) return;

        string dir = Path.GetDirectoryName(tab.OriginalFilePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string stem = Path.GetFileNameWithoutExtension(tab.OriginalFilePath);
        string ext = Path.GetExtension(tab.OriginalFilePath);
        string copyPath = Path.Combine(dir, $"{stem} (Copy {_untitledCounter++}){ext}");

        var dup = tab.CreateDuplicate(copyPath, CreateTempPdfPath);
        if (dup is null) return;
        if (dup is PdfWorkspaceViewModel pdfDup) WirePdfWorkspaceHandlers(pdfDup);

        int insertAt = Math.Clamp(OpenTabs.IndexOf(tab) + 1, 0, OpenTabs.Count);
        OpenTabs.Insert(insertAt, dup);
        RefreshFilteredOpenTabs();
        await ActivateTabAsync(dup);
    }

    public void MoveTab(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= OpenTabs.Count || toIndex < 0 || toIndex >= OpenTabs.Count || fromIndex == toIndex)
        {
            return;
        }
        OpenTabs.Move(fromIndex, toIndex);
        RefreshFilteredOpenTabs();
    }

    [RelayCommand]
    private async Task SwitchTabAsync(DocumentTabViewModel? tab)
    {
        if (tab is null || ReferenceEquals(tab, ActiveTab)) return;
        await ActivateTabAsync(tab);
    }

    [RelayCommand]
    private async Task NextTabAsync()
    {
        if (OpenTabs.Count <= 1 || ActiveTab is null) return;
        int idx = OpenTabs.IndexOf(ActiveTab);
        await ActivateTabAsync(OpenTabs[(idx + 1) % OpenTabs.Count]);
    }

    [RelayCommand]
    private async Task PreviousTabAsync()
    {
        if (OpenTabs.Count <= 1 || ActiveTab is null) return;
        int idx = OpenTabs.IndexOf(ActiveTab);
        await ActivateTabAsync(OpenTabs[(idx - 1 + OpenTabs.Count) % OpenTabs.Count]);
    }

    [RelayCommand]
    private async Task CopyTabFullPathAsync(DocumentTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is null || RequestCopyToClipboard is null) return;
        await RequestCopyToClipboard.Invoke(tab.OriginalFilePath);
        ShowToast("Copied full path");
    }

    [RelayCommand]
    private void RevealInExplorer(DocumentTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is not null) RevealPathInExplorer(tab.OriginalFilePath);
    }

    [RelayCommand]
    private void BreadcrumbNavigate(BreadcrumbSegment? segment)
    {
        if (segment is not null && !string.IsNullOrWhiteSpace(segment.FullPath))
        {
            RevealPathInExplorer(segment.FullPath);
        }
    }

    private void RevealPathInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowToast("Save this document first to open its folder.");
            return;
        }

        string? dir = Directory.Exists(path) ? path : Path.GetDirectoryName(path);
        if (!File.Exists(path) && (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)))
        {
            ShowToast("Save this document first to open its folder.");
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                string args = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{dir}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
            }
            else if (OperatingSystem.IsMacOS())
            {
                string args = File.Exists(path) ? $"-R \"{path}\"" : $"\"{dir}\"";
                Process.Start(new ProcessStartInfo("open", args) { UseShellExecute = false });
            }
            else if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
            {
                Process.Start(new ProcessStartInfo("xdg-open", $"\"{dir}\"") { UseShellExecute = false });
            }
        }
        catch (Exception ex)
        {
            Services.CrashLogger.LogException(ex, "MainWindowViewModel.RevealPathInExplorer");
            ShowToast("Could not open containing folder.");
        }
    }

    [RelayCommand]
    private async Task CloseOtherTabsAsync(DocumentTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is null) return;
        foreach (var t in OpenTabs.Where(t => !ReferenceEquals(t, tab) && !t.IsPinned).ToList())
        {
            await CloseTabForceAsync(t);
        }
        await ActivateTabAsync(tab);
    }

    [RelayCommand]
    private async Task CloseTabsToRightAsync(DocumentTabViewModel? tab)
    {
        tab ??= ActiveTab;
        if (tab is null) return;
        int idx = OpenTabs.IndexOf(tab);
        if (idx < 0 || idx >= OpenTabs.Count - 1) return;
        foreach (var t in OpenTabs.Skip(idx + 1).Where(t => !t.IsPinned).ToList())
        {
            await CloseTabForceAsync(t);
        }
    }

    [RelayCommand]
    private async Task SelectTabByNumberAsync(object? numberArg)
    {
        if (OpenTabs.Count == 0) return;
        int num = numberArg switch
        {
            int i => i,
            string s when int.TryParse(s, out int parsed) => parsed,
            _ => 0
        };
        if (num <= 0) return;
        int idx = num == 9 ? OpenTabs.Count - 1 : Math.Clamp(num - 1, 0, OpenTabs.Count - 1);
        await ActivateTabAsync(OpenTabs[idx]);
    }
}
