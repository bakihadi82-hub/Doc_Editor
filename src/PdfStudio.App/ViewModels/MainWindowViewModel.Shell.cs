using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.App.Services;
using PdfStudio.App.Themes;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public enum CommandBarMode
{
    Ribbon,
    Classic
}

public enum RibbonTabKind
{
    Home,
    Insert,
    Layout,
    Review,
    View,
    PdfTools,
    Spreadsheet,
    TableDesign,
    ImageTools,
    MarkdownCode,
    Presentation
}

public enum BackstagePageKind
{
    Home,
    New,
    Open,
    Info,
    SaveAs,
    Print,
    Export,
    Options
}

public enum NavigationPaneTabKind
{
    Headings,
    Pages,
    Results
}

public sealed record SearchResultItem(string DisplayText, string LocationLabel, int MatchIndex, int? PageIndex = null);

public sealed partial class MainWindowViewModel
{
    [ObservableProperty] private CommandBarMode _uiMode = CommandBarMode.Ribbon;
    [ObservableProperty] private bool _isCompactRibbon;
    [ObservableProperty] private RibbonTabKind _selectedRibbonTab = RibbonTabKind.Home;
    [ObservableProperty] private bool _isBackstageOpen;
    [ObservableProperty] private BackstagePageKind _activeBackstagePage = BackstagePageKind.Home;
    [ObservableProperty] private NavigationPaneTabKind _activeNavigationTab = NavigationPaneTabKind.Headings;
    [ObservableProperty] private string _replaceQuery = string.Empty;
    [ObservableProperty] private bool _isReplaceBarVisible;
    [ObservableProperty] private string _measurementUnits = "Inches";
    [ObservableProperty] private string _defaultDocumentFont = "Calibri";
    [ObservableProperty] private int _autoSaveIntervalSeconds = 60;
    [ObservableProperty] private string _spellCheckLanguage = "en-US";
    [ObservableProperty] private bool _isQatMenuOpen;
    [ObservableProperty] private bool _reduceMotion;

    public ObservableCollection<OutlineNode> ActiveNavigationOutline { get; } = [];
    public ObservableCollection<SearchResultItem> SearchResultItems { get; } = [];
    public ObservableCollection<string> RecentFolders { get; } = [];

    public bool IsRibbonMode => UiMode == CommandBarMode.Ribbon;
    public bool IsClassicMode => UiMode == CommandBarMode.Classic;
    public bool ShowExpandedRibbonBand => IsRibbonMode && !IsCompactRibbon;
    public bool ShowCompactRibbonBand => IsRibbonMode && IsCompactRibbon;

    public bool IsRibbonHomeTab => SelectedRibbonTab == RibbonTabKind.Home;
    public bool IsRibbonInsertTab => SelectedRibbonTab == RibbonTabKind.Insert;
    public bool IsRibbonLayoutTab => SelectedRibbonTab == RibbonTabKind.Layout;
    public bool IsRibbonReviewTab => SelectedRibbonTab == RibbonTabKind.Review;
    public bool IsRibbonViewTab => SelectedRibbonTab == RibbonTabKind.View;
    public bool IsRibbonPdfToolsTab => SelectedRibbonTab == RibbonTabKind.PdfTools;
    public bool IsRibbonSpreadsheetTab => SelectedRibbonTab == RibbonTabKind.Spreadsheet;
    public bool IsRibbonTableDesignTab => SelectedRibbonTab == RibbonTabKind.TableDesign;
    public bool IsRibbonImageToolsTab => SelectedRibbonTab == RibbonTabKind.ImageTools;
    public bool IsRibbonMarkdownCodeTab => SelectedRibbonTab == RibbonTabKind.MarkdownCode;
    public bool IsRibbonPresentationTab => SelectedRibbonTab == RibbonTabKind.Presentation;

    public bool ShowPdfToolsTab => IsPdfWorkspaceActive;
    public bool ShowSpreadsheetTab => IsSpreadsheetWorkspaceActive;
    public bool ShowTableDesignTab => ActiveRichDocTab?.IsTableSelected == true;
    public bool ShowImageToolsTab => IsImageWorkspaceActive;
    public bool ShowMarkdownCodeTab => IsMarkdownWorkspaceActive;
    public bool ShowPresentationTab => IsPresentationWorkspaceActive;

    public bool IsBackstageHome => ActiveBackstagePage == BackstagePageKind.Home;
    public bool IsBackstageNew => ActiveBackstagePage == BackstagePageKind.New;
    public bool IsBackstageOpenPage => ActiveBackstagePage == BackstagePageKind.Open;
    public bool IsBackstageInfo => ActiveBackstagePage == BackstagePageKind.Info;
    public bool IsBackstageSaveAs => ActiveBackstagePage == BackstagePageKind.SaveAs;
    public bool IsBackstagePrint => ActiveBackstagePage == BackstagePageKind.Print;
    public bool IsBackstageExport => ActiveBackstagePage == BackstagePageKind.Export;
    public bool IsBackstageOptions => ActiveBackstagePage == BackstagePageKind.Options;

    public bool IsHeadingsNavTabActive => ActiveNavigationTab == NavigationPaneTabKind.Headings;
    public bool IsResultsNavTabActive => ActiveNavigationTab == NavigationPaneTabKind.Results;
    public bool IsLeftRailVisible => HasOpenDocument;
    public bool IsLeftRailCollapsed => HasOpenDocument && !IsLeftPanelOpen;
    public bool IsLeftNavVisible => HasOpenDocument && IsLeftPanelOpen;
    public bool ShowPresentationSlideThumbnails => IsHeadingsNavTabActive && IsPresentationWorkspaceActive;
    public bool ShowStandardOutlineList => IsHeadingsNavTabActive && !IsPresentationWorkspaceActive;
    public bool ShowPdfPageQuickActions => IsPdfWorkspaceActive && IsPagesTabActive;
    public bool IsRightInspectorVisible => HasOpenDocument && IsRightPanelOpen;
    public bool CanReplaceActiveWorkspace => ActiveCapabilities.HasFlag(WorkspaceCapabilities.CanReplace);
    public bool CanZoomActiveWorkspace => HasOpenDocument && ActiveCapabilities.HasFlag(WorkspaceCapabilities.CanZoom);
    public bool ShowStatusPageJump => HasOpenDocument && IsPdfWorkspaceActive;
    public bool HasRecentFolders => RecentFolders.Count > 0;
    public bool HasActiveNavigationOutline => ActiveNavigationOutline.Count > 0;
    public bool HasSearchResultItems => SearchResultItems.Count > 0;

    public string NavigationOutlineTabLabel => ActiveTab switch
    {
        SpreadsheetWorkspaceViewModel => "Sheets",
        PdfWorkspaceViewModel => "Outline",
        PresentationWorkspaceViewModel => "Slides",
        _ => "Headings"
    };

    public string WindowHeaderTitle => HasOpenDocument ? DocumentTitle : "Document Studio";
    public string WindowSaveStateBadge =>
        !HasOpenDocument ? string.Empty
        : HasUnsavedChanges ? "Unsaved"
        : ActiveTab?.IsReadOnly == true ? "Read-Only"
        : "Saved";

    public string StatusPageOrPositionText => !HasOpenDocument
        ? "Ready"
        : ActiveTab switch
        {
            PdfWorkspaceViewModel => PageCounterText,
            SpreadsheetWorkspaceViewModel => ActiveStatusSnapshot.SelectionOrPositionLabel ?? "Sheet1",
            MarkdownTextWorkspaceViewModel => ActiveStatusSnapshot.SelectionOrPositionLabel ?? "Ln 1, Col 1",
            ImageWorkspaceViewModel => ActiveStatusSnapshot.SelectionOrPositionLabel ?? "Image",
            PresentationWorkspaceViewModel p => p.SlideCounterText,
            RichDocWorkspaceViewModel r => $"Page {r.CurrentPage} of {r.TotalPages}",
            _ => ActiveStatusSnapshot.SummaryText
        };

    public string StatusStatsText => !HasOpenDocument
        ? string.Empty
        : ActiveTab switch
        {
            RichDocWorkspaceViewModel r when r.StatusSnapshot.WordCount is int wc => $"{wc:N0} words",
            MarkdownTextWorkspaceViewModel m when m.StatusSnapshot.WordCount is int wc => $"{wc:N0} words • {m.LineCount:N0} lines",
            SpreadsheetWorkspaceViewModel s when s.ActiveSheet is { } sh => $"{sh.Rows.Count:N0} rows × {sh.ColumnCount} cols",
            PresentationWorkspaceViewModel p => p.SlideCount == 1 ? "1 slide" : $"{p.SlideCount} slides",
            PdfWorkspaceViewModel => ActivePageSizeLabel + " pt",
            _ => string.Empty
        };

    public string StatusFormatText => HasOpenDocument ? (ActiveStatusSnapshot.FormatLabel ?? string.Empty) : string.Empty;
    public string StatusEncodingText => HasOpenDocument ? (ActiveStatusSnapshot.EncodingLabel ?? string.Empty) : string.Empty;
    public bool HasStatusStats => !string.IsNullOrWhiteSpace(StatusStatsText);
    public bool HasStatusEncoding => !string.IsNullOrWhiteSpace(StatusEncodingText);
    public bool HasActiveRichDocOrPdf => IsRichDocWorkspaceActive || IsPdfWorkspaceActive;

    public double StatusZoomValue
    {
        get => ZoomPercent;
        set
        {
            int clamped = Math.Clamp((int)Math.Round(value), 25, 400);
            if (clamped != ZoomPercent) ZoomPercent = clamped;
        }
    }

    public IReadOnlyList<string> AvailableUnits { get; } = ["Inches", "Centimeters"];
    public IReadOnlyList<string> AvailableDefaultFonts { get; } = ["Calibri", "Aptos", "Segoe UI", "Georgia", "Times New Roman", "Arial"];
    public IReadOnlyList<string> AvailableLanguages { get; } = ["en-US", "en-CA", "en-GB"];
    public IReadOnlyList<int> AvailableAutoSaveIntervals { get; } = [30, 60, 120, 300];

    partial void OnUiModeChanged(CommandBarMode value)
    {
        OnPropertyChanged(nameof(IsRibbonMode));
        OnPropertyChanged(nameof(IsClassicMode));
        OnPropertyChanged(nameof(ShowExpandedRibbonBand));
        OnPropertyChanged(nameof(ShowCompactRibbonBand));
        if (!_suppressSettingsPersist) SaveSettingsSnapshot();
    }

    partial void OnIsCompactRibbonChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowExpandedRibbonBand));
        OnPropertyChanged(nameof(ShowCompactRibbonBand));
        if (!_suppressSettingsPersist) SaveSettingsSnapshot();
    }

    partial void OnSelectedRibbonTabChanged(RibbonTabKind value)
    {
        OnPropertyChanged(nameof(IsRibbonHomeTab));
        OnPropertyChanged(nameof(IsRibbonInsertTab));
        OnPropertyChanged(nameof(IsRibbonLayoutTab));
        OnPropertyChanged(nameof(IsRibbonReviewTab));
        OnPropertyChanged(nameof(IsRibbonViewTab));
        OnPropertyChanged(nameof(IsRibbonPdfToolsTab));
        OnPropertyChanged(nameof(IsRibbonSpreadsheetTab));
        OnPropertyChanged(nameof(IsRibbonTableDesignTab));
        OnPropertyChanged(nameof(IsRibbonImageToolsTab));
        OnPropertyChanged(nameof(IsRibbonMarkdownCodeTab));
        OnPropertyChanged(nameof(IsRibbonPresentationTab));
    }

    partial void OnActiveBackstagePageChanged(BackstagePageKind value)
    {
        OnPropertyChanged(nameof(IsBackstageHome));
        OnPropertyChanged(nameof(IsBackstageNew));
        OnPropertyChanged(nameof(IsBackstageOpenPage));
        OnPropertyChanged(nameof(IsBackstageInfo));
        OnPropertyChanged(nameof(IsBackstageSaveAs));
        OnPropertyChanged(nameof(IsBackstagePrint));
        OnPropertyChanged(nameof(IsBackstageExport));
        OnPropertyChanged(nameof(IsBackstageOptions));
    }

    partial void OnActiveNavigationTabChanged(NavigationPaneTabKind value)
    {
        IsPagesTabActive = value == NavigationPaneTabKind.Pages;
        OnPropertyChanged(nameof(IsHeadingsNavTabActive));
        OnPropertyChanged(nameof(IsResultsNavTabActive));
        OnPropertyChanged(nameof(ShowPresentationSlideThumbnails));
        OnPropertyChanged(nameof(ShowStandardOutlineList));
        OnPropertyChanged(nameof(ShowPdfPageQuickActions));
    }

    partial void OnReduceMotionChanged(bool value)
    {
        Motion.M3MotionSettings.ReduceMotion = value;
        if (!_suppressSettingsPersist) SaveSettingsSnapshot();
    }

    partial void OnMeasurementUnitsChanged(string value)
    {
        if (ActiveRichDocTab is not null) ActiveRichDocTab.MeasurementUnits = value;
        if (!_suppressSettingsPersist) SaveSettingsSnapshot();
    }
    partial void OnDefaultDocumentFontChanged(string value) { if (!_suppressSettingsPersist) SaveSettingsSnapshot(); }
    partial void OnAutoSaveIntervalSecondsChanged(int value)
    {
        SyncAutoSaveTimerInterval();
        if (!_suppressSettingsPersist) SaveSettingsSnapshot();
    }
    partial void OnSpellCheckLanguageChanged(string value)
    {
        if (ActiveRichDocTab is not null) ActiveRichDocTab.SpellCheckLanguage = value;
        if (!_suppressSettingsPersist) SaveSettingsSnapshot();
    }

    private void NotifyShellStateChanged()
    {
        SyncRichDocSubscriptions(ActiveTab);
        OnPropertyChanged(nameof(ShowPdfToolsTab));
        OnPropertyChanged(nameof(ShowSpreadsheetTab));
        OnPropertyChanged(nameof(ShowTableDesignTab));
        OnPropertyChanged(nameof(ShowImageToolsTab));
        OnPropertyChanged(nameof(ShowMarkdownCodeTab));
        OnPropertyChanged(nameof(ShowPresentationTab));
        OnPropertyChanged(nameof(IsLeftRailVisible));
        OnPropertyChanged(nameof(IsLeftRailCollapsed));
        OnPropertyChanged(nameof(IsLeftNavVisible));
        OnPropertyChanged(nameof(ShowPresentationSlideThumbnails));
        OnPropertyChanged(nameof(ShowStandardOutlineList));
        OnPropertyChanged(nameof(ShowPdfPageQuickActions));
        OnPropertyChanged(nameof(IsRightInspectorVisible));
        OnPropertyChanged(nameof(CanReplaceActiveWorkspace));
        OnPropertyChanged(nameof(CanUseRegexSearch));
        OnPropertyChanged(nameof(CanGoToActiveWorkspace));
        OnPropertyChanged(nameof(GoToPromptLabel));
        OnPropertyChanged(nameof(CanZoomActiveWorkspace));
        OnPropertyChanged(nameof(ShowStatusPageJump));
        OnPropertyChanged(nameof(NavigationOutlineTabLabel));
        OnPropertyChanged(nameof(WindowHeaderTitle));
        OnPropertyChanged(nameof(WindowSaveStateBadge));
        OnPropertyChanged(nameof(StatusPageOrPositionText));
        OnPropertyChanged(nameof(StatusStatsText));
        OnPropertyChanged(nameof(HasStatusStats));
        OnPropertyChanged(nameof(StatusFormatText));
        OnPropertyChanged(nameof(StatusEncodingText));
        OnPropertyChanged(nameof(HasStatusEncoding));
        OnPropertyChanged(nameof(StatusZoomValue));
        OnPropertyChanged(nameof(HasActiveRichDocOrPdf));
        SyncContextualRibbonTab();
    }

    private void SyncContextualRibbonTab()
    {
        bool invalidContextual = SelectedRibbonTab switch
        {
            RibbonTabKind.PdfTools => !ShowPdfToolsTab,
            RibbonTabKind.Spreadsheet => !ShowSpreadsheetTab,
            RibbonTabKind.TableDesign => !ShowTableDesignTab,
            RibbonTabKind.ImageTools => !ShowImageToolsTab,
            RibbonTabKind.MarkdownCode => !ShowMarkdownCodeTab,
            RibbonTabKind.Presentation => !ShowPresentationTab,
            _ => false
        };
        if (invalidContextual)
        {
            SelectedRibbonTab = RibbonTabKind.Home;
        }

        if (!IsPdfWorkspaceActive && ActiveNavigationTab == NavigationPaneTabKind.Pages)
        {
            ActiveNavigationTab = NavigationPaneTabKind.Headings;
        }
    }

    public void RefreshActiveNavigationOutline()
    {
        ActiveNavigationOutline.Clear();
        if (ActiveTab is not null)
        {
            foreach (var node in ActiveTab.NavigationOutline)
            {
                ActiveNavigationOutline.Add(node);
            }
        }
        OnPropertyChanged(nameof(HasActiveNavigationOutline));
    }

    private void RefreshRecentFolders()
    {
        RecentFolders.Clear();
        foreach (string dir in RecentFiles
            .Select(r => r.ParentFolder)
            .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8))
        {
            RecentFolders.Add(dir);
        }
        OnPropertyChanged(nameof(HasRecentFolders));
    }

    [RelayCommand] private void SetRibbonMode() => UiMode = CommandBarMode.Ribbon;
    [RelayCommand] private void SetClassicMode() => UiMode = CommandBarMode.Classic;
    [RelayCommand] private void ToggleUiMode() => UiMode = IsRibbonMode ? CommandBarMode.Classic : CommandBarMode.Ribbon;
    [RelayCommand] private void ToggleCompactRibbon() => IsCompactRibbon = !IsCompactRibbon;
    [RelayCommand] private void ToggleQatMenu() => IsQatMenuOpen = !IsQatMenuOpen;

    [RelayCommand]
    private void SelectRibbonTab(object? parameter)
    {
        IsBackstageOpen = false;
        if (parameter is RibbonTabKind kind) SelectedRibbonTab = kind;
        else if (parameter is string s && Enum.TryParse<RibbonTabKind>(s, ignoreCase: true, out var parsed)) SelectedRibbonTab = parsed;
    }

    [RelayCommand]
    private void OpenBackstage(object? parameter)
    {
        RefreshRecentFolders();
        if (parameter is BackstagePageKind page) ActiveBackstagePage = page;
        else if (parameter is string s && Enum.TryParse<BackstagePageKind>(s, ignoreCase: true, out var parsed)) ActiveBackstagePage = parsed;
        else ActiveBackstagePage = BackstagePageKind.Home;
        IsBackstageOpen = true;
        if (ActiveBackstagePage == BackstagePageKind.Print)
        {
            _ = LoadPrintPreviewAsync();
        }
    }

    [RelayCommand]
    private void OpenPrintBackstage()
    {
        if (!HasOpenDocument) return;
        RefreshRecentFolders();
        ActiveBackstagePage = BackstagePageKind.Print;
        IsBackstageOpen = true;
        _ = LoadPrintPreviewAsync();
    }

    [RelayCommand] private void CloseBackstage() => IsBackstageOpen = false;

    [RelayCommand]
    private void SelectBackstagePage(object? parameter)
    {
        if (parameter is BackstagePageKind page) ActiveBackstagePage = page;
        else if (parameter is string s && Enum.TryParse<BackstagePageKind>(s, ignoreCase: true, out var parsed)) ActiveBackstagePage = parsed;
        if (ActiveBackstagePage == BackstagePageKind.Print)
        {
            _ = LoadPrintPreviewAsync();
        }
    }

    public Task LoadPrintPreviewAsync(CancellationToken ct = default)
    {
        int currentPageOneBased = ActiveTab?.StatusSnapshot.CurrentPage ?? 1;
        return PrintPreview.LoadForWorkspaceAsync(ActiveTab, Math.Max(1, currentPageOneBased), ct);
    }

    [RelayCommand] private void SelectHeadingsNavTab() => ActiveNavigationTab = NavigationPaneTabKind.Headings;
    [RelayCommand] private void SelectResultsNavTab() => ActiveNavigationTab = NavigationPaneTabKind.Results;

    [RelayCommand]
    private void SelectNavDestination(string? destination)
    {
        if (string.IsNullOrWhiteSpace(destination)) return;
        if (!Enum.TryParse<NavigationPaneTabKind>(destination, ignoreCase: true, out var target)) return;

        if (IsLeftPanelOpen && ActiveNavigationTab == target)
        {
            IsLeftPanelOpen = false;
            return;
        }

        ActiveNavigationTab = target;
        IsLeftPanelOpen = true;
    }

    [RelayCommand]
    private void NavigateOutlineNode(OutlineNode? node)
    {
        if (node is null || ActiveTab is null) return;
        switch (ActiveTab)
        {
            case PdfWorkspaceViewModel when node.TargetPageIndex is int pageIdx && pageIdx >= 0 && pageIdx < Pages.Count:
                CurrentPage = pageIdx + 1;
                RequestScrollToPage?.Invoke(pageIdx);
                break;
            case SpreadsheetWorkspaceViewModel sheet when node.TargetPageIndex is int sIdx && sIdx >= 0 && sIdx < sheet.Sheets.Count:
                sheet.SelectSheetCommand.Execute(sheet.Sheets[sIdx]);
                break;
            case PresentationWorkspaceViewModel pres when node.TargetPageIndex is int slIdx && slIdx >= 0 && slIdx < pres.SlideCount:
                pres.SelectSlideIndex(slIdx);
                break;
            case RichDocWorkspaceViewModel doc when Guid.TryParse(node.TargetAnchor, out var blockId):
                var block = doc.Blocks.FirstOrDefault(b => b.Id == blockId);
                if (block is not null) doc.SelectBlockCommand.Execute(block);
                break;
            case MarkdownTextWorkspaceViewModel md when node.TargetAnchor is { } a && a.StartsWith("line:", StringComparison.Ordinal)
                && int.TryParse(a[5..], out int lineNo):
                md.ScrollToLine(lineNo);
                break;
        }
    }

    [RelayCommand]
    private void FitToWindow()
    {
        if (ActiveImageTab is not null) ActiveImageTab.FitToScreenCommand.Execute(null);
        else FitToPage();
    }

    [RelayCommand]
    private void OpenRecentFolder(string? folderPath)
    {
        if (!string.IsNullOrWhiteSpace(folderPath)) RevealPathInExplorer(folderPath);
    }

    [RelayCommand]
    private async Task NewBlankPdfDocumentAsync()
    {
        IsBackstageOpen = false;
        IsNewTabMenuOpen = false;
        try
        {
            string tempPdf = CreateTempPdfPath("blank");
            DocumentTemplateFactory.CreateBlankPdfFile(tempPdf);
            await LoadFileAsync(tempPdf);
            if (ActivePdfTab is not null)
            {
                ActivePdfTab.Title = $"Document-{_untitledCounter++}.pdf";
                ActivePdfTab.IsDirty = true;
                HasUnsavedChanges = true;
                DocumentTitle = ActivePdfTab.Title;
                NotifyShellStateChanged();
            }
        }
        catch (Exception ex)
        {
            ShowExceptionDialog(ex, "MainWindowViewModel.NewBlankPdfDocumentAsync");
        }
    }

    [RelayCommand]
    private async Task NewRichDocFromTemplateAsync(string? templateId)
    {
        IsBackstageOpen = false;
        IsNewTabMenuOpen = false;
        string id = string.IsNullOrWhiteSpace(templateId) ? "blank" : templateId;
        string label = id switch
        {
            "business-letter" => "Business-Letter",
            "report" => "Report",
            "meeting-notes" => "Meeting-Notes",
            "invoice" => "Invoice",
            _ => "Document"
        };
        string name = $"{label}-{_untitledCounter++}.docx";
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), name);
        var flow = DocumentTemplateFactory.BuildFlowTemplate(id, DefaultDocumentFont);
        var tab = new RichDocWorkspaceViewModel(path);
        tab.LoadFromFlowDocument(flow);
        tab.IsLoaded = true;
        tab.IsDirty = id != "blank";
        OpenTabs.Add(tab);
        RefreshFilteredOpenTabs();
        await ActivateTabAsync(tab);
    }

    [RelayCommand]
    private async Task ExportActiveFormatAsync(string? targetFormat)
    {
        if (ActiveTab is null || RequestSaveFilePath is null || string.IsNullOrWhiteSpace(targetFormat)) return;
        string stem = Path.GetFileNameWithoutExtension(ActiveTab.Title);

        if (string.Equals(targetFormat, "PDF", StringComparison.OrdinalIgnoreCase))
        {
            IsBackstageOpen = false;
            await ExportToPdfAsync();
            return;
        }

        if (!Enum.TryParse<ExportFormat>(targetFormat, ignoreCase: true, out var fmt)) return;
        string ext = fmt switch
        {
            ExportFormat.Markdown => "md",
            ExportFormat.PlainText => "txt",
            ExportFormat.Jpeg => "jpg",
            _ => fmt.ToString().ToLowerInvariant()
        };

        string? path = await RequestSaveFilePath.Invoke($"{stem}.{ext}");
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            IsBackstageOpen = false;
            var result = await ActiveTab.ExportAsync(fmt, path);
            if (!result.Succeeded)
            {
                ShowErrorDialog(result.Message ?? $"Could not export to {targetFormat}.", "Export Failed");
                return;
            }
            StatusMessage = $"Exported {Path.GetFileName(path)}";
            ShowToast($"Exported {targetFormat.ToUpperInvariant()}");
        }
        catch (Exception ex)
        {
            ShowExceptionDialog(ex, "MainWindowViewModel.ExportActiveFormatAsync", path);
        }
    }
}
