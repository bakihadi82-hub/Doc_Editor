using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.App.Services;
using PdfStudio.App.Themes;
using PdfStudio.Core.Annotations;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Forms;
using PdfStudio.Core.Rendering;
using PdfStudio.Editing.PdfSharp;

namespace PdfStudio.App.ViewModels;

public sealed record CommandPaletteItem(string Id, string Title, string Category, string Shortcut, Action Execute);

public sealed partial class MainWindowViewModel : ObservableObject, IWorkspaceController
{
    private readonly IPdfRenderEngine _renderEngine;
    private readonly IPdfEditorService _editorService;
    private readonly IDocumentFormatRegistry _formatRegistry;
    private readonly string? _settingsFilePath;
    private readonly List<PdfTextMatch> _searchMatches = [];
    private readonly List<string> _tempWorkingFiles = [];
    private CancellationTokenSource? _searchCts;

    public const int DefaultVisibleThumbnailCount = ThumbnailManagerViewModel.DefaultVisibleThumbnailCount;
    public const int ThumbnailOverscanCount = ThumbnailManagerViewModel.ThumbnailOverscanCount;

    public ThumbnailManagerViewModel Thumbnails { get; }

    public int MaxCachedThumbnails
    {
        get => Thumbnails.MaxCachedThumbnails;
        set => Thumbnails.MaxCachedThumbnails = value;
    }

    public int CachedThumbnailCount => Thumbnails.CachedThumbnailCount;
    private bool _suppressPageScrollEvent;
    private bool _suppressZoomSync;
    private bool _suppressThemeSync;
    private ThemePreset _lastDarkTheme = ThemeManager.Obsidian;
    private ThemePreset _lastLightTheme = ThemeManager.StudioLight;

    private static readonly int[] ZoomStops = [25, 50, 75, 100, 125, 150, 200, 300, 400];

    [ObservableProperty] private bool _isDarkMode = true;
    [ObservableProperty] private ThemePreset _selectedTheme = ThemeManager.Obsidian;
    [ObservableProperty] private bool _isLeftPanelOpen = true;
    [ObservableProperty] private bool _isRightPanelOpen = true;
    [ObservableProperty] private bool _isPagesTabActive = true;
    [ObservableProperty] private bool _isSearchBarOpen;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private int _activeSearchMatchIndex = -1;
    [ObservableProperty] private int _totalSearchMatches;
    [ObservableProperty] private string _documentTitle = "No file open";
    [ObservableProperty] private string? _documentPath;
    [ObservableProperty] private bool _hasUnsavedChanges;
    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private int _zoomPercent = 100;
    [ObservableProperty] private double _cursorXPt;
    [ObservableProperty] private double _cursorYPt;
    [ObservableProperty] private string _activePageSizeLabel = "612 × 792";
    [ObservableProperty] private bool _hasOpenDocument;
    [ObservableProperty] private string _statusMessage = "Ready";
    [ObservableProperty] private DocumentTabViewModel? _activeTab;
    [ObservableProperty] private bool _flattenFormsOnSave;
    [ObservableProperty] private double _leftSidebarWidth = 220.0;
    [ObservableProperty] private double _windowWidth = 1360.0;
    [ObservableProperty] private double _windowHeight = 860.0;
    [ObservableProperty] private bool _isWindowMaximized;
    [ObservableProperty] private bool _isPageJumpEditing;
    [ObservableProperty] private string _pageJumpInput = "1";

    public int ContextPageIndex { get; set; }
    public PdfPoint ContextPagePointPt { get; set; }

    public LruBitmapCache BitmapCache { get; } = new(512L * 1024 * 1024);
    public IPdfRenderEngine RenderEngine => _renderEngine;
    public IDocumentFormatRegistry FormatRegistry => _formatRegistry;

    public ObservableCollection<PdfPageInfo> Pages { get; } = [];
    public ObservableCollection<PageThumbnailViewModel> PageThumbnails => Thumbnails.PageThumbnails;
    public ObservableCollection<PdfOutlineNode> OutlineNodes { get; } = [];
    public ObservableCollection<DocumentTabViewModel> OpenTabs { get; } = [];
    public ObservableCollection<PdfFormField> FormFields { get; } = [];
    public ObservableCollection<ThemeOptionViewModel> ThemeOptions { get; } = [];
    public ObservableCollection<ThemeOptionViewModel> LightThemeOptions { get; } = [];
    public ObservableCollection<ThemeOptionViewModel> DarkThemeOptions { get; } = [];
    public ObservableCollection<RecentFileEntry> RecentFiles { get; } = [];

    public IDocumentWorkspace? ActiveWorkspace => ActiveTab;
    public IReadOnlyList<IDocumentWorkspace> OpenWorkspaces => OpenTabs;
    public WorkspaceCapabilities ActiveCapabilities => ActiveTab?.Capabilities ?? WorkspaceCapabilities.None;
    public StatusBarSnapshot ActiveStatusSnapshot => ActiveTab?.StatusSnapshot ?? StatusBarSnapshot.Empty;

    public IBrush SelectedThemeAccentBrush => new SolidColorBrush(Color.Parse(SelectedTheme.AccentHex));
    public bool HasRecentFiles => RecentFiles.Count > 0;

    public IReadOnlyList<PdfTextMatch> SearchMatches => _searchMatches;
    public PdfTextMatch? ActiveSearchMatch =>
        ActiveSearchMatchIndex >= 0 && ActiveSearchMatchIndex < _searchMatches.Count
            ? _searchMatches[ActiveSearchMatchIndex]
            : null;

    public bool IsOutlineTabActive => !IsPagesTabActive;
    public string PageCounterText => $"Page {CurrentPage} of {TotalPages}";
    public string ZoomText => $"{ZoomPercent}%";
    public string CoordinateText => $"{CursorXPt,5:0.0} × {CursorYPt,5:0.0}";
    public string SearchCounterText => TotalSearchMatches > 0
        ? $"{ActiveSearchMatchIndex + 1} of {TotalSearchMatches}"
        : "0 of 0";

    public bool CanUndo => ActiveTab?.CanUndo ?? false;
    public bool CanRedo => ActiveTab?.CanRedo ?? false;

    public event Func<Task<string?>>? RequestOpenFilePath;
    public event Func<Task<IReadOnlyList<string>?>>? RequestOpenMultipleFilePaths;
    public event Func<string, Task<string?>>? RequestSaveFilePath;
    public event Func<Task<byte[]?>>? RequestImportPngBytes;
    public event Action? RequestClearSignaturePad;
    public event Action<int>? RequestScrollToPage;
    public event Action<PdfTextMatch>? RequestScrollToMatch;
    public event Action<double>? RequestScrollViewportByFraction;
    public event Action? RequestFitToWidth;
    public event Action? RequestFitToPage;
    public event Action? RequestInvalidateCanvas;
    public event Action<int>? RequestTargetZoom;
    public event Action? RequestFocusSearchBox;
    public event Action? RequestFocusPageJumpBox;
    public event Func<string, Task>? RequestCopyToClipboard;
    public event Action? RequestTabCrossfade;
    public event Action? RequestUpdateThumbnailViewport;

    public MainWindowViewModel(
        IPdfRenderEngine renderEngine,
        IPdfEditorService? editorService = null,
        string? settingsFilePath = null,
        IDocumentFormatRegistry? formatRegistry = null)
    {
        _renderEngine = renderEngine;
        _editorService = editorService ?? new PdfSharpEditorService();
        _formatRegistry = formatRegistry ?? DocumentFormatRegistration.CreateDefaultRegistry();
        _settingsFilePath = settingsFilePath;

        Thumbnails = new ThumbnailManagerViewModel(
            () => _renderEngine.IsOpen,
            request => _renderEngine.RenderPageAsync(request));
        Thumbnails.RequestUpdateThumbnailViewport += () => RequestUpdateThumbnailViewport?.Invoke();

        AnnotationToolbar = new AnnotationToolbarViewModel(
            onToolChanged: value =>
            {
                if (value != PdfToolKind.Select) ClearPdfTextSelection();
                if (value != PdfToolKind.EditText) CancelInlinePdfTextEdit();
            },
            onAnnotationTextMutated: () =>
            {
                HasUnsavedChanges = true;
                if (ActivePdfTab is not null) ActivePdfTab.EditPlan.HasChanges = true;
            },
            onInvalidateCanvas: () => RequestInvalidateCanvas?.Invoke());
        AnnotationToolbar.PropertyChanged += OnAnnotationToolbarPropertyChanged;

        Modals = new ModalDialogServiceViewModel();
        Modals.PropertyChanged += OnModalsPropertyChanged;

        foreach (var preset in ThemeManager.AllPresets)
        {
            var option = new ThemeOptionViewModel(preset);
            ThemeOptions.Add(option);
            if (preset.IsDark) DarkThemeOptions.Add(option);
            else LightThemeOptions.Add(option);
        }

        BuildCommandPalette();

        var loadedSettings = ThemeManager.LoadAppSettings(_settingsFilePath);
        _windowWidth = loadedSettings.WindowWidth;
        _windowHeight = loadedSettings.WindowHeight;
        _isWindowMaximized = loadedSettings.IsMaximized;
        _leftSidebarWidth = loadedSettings.LeftSidebarWidth;
        _isLeftPanelOpen = loadedSettings.IsLeftPanelOpen;
        _isRightPanelOpen = loadedSettings.IsRightPanelOpen;

        foreach (var recent in loadedSettings.RecentFiles)
        {
            RecentFiles.Add(recent);
        }
        OnPropertyChanged(nameof(HasRecentFiles));

        ApplyThemeInternal(ThemeManager.GetByIdOrName(loadedSettings.ThemeId), persist: false);
    }

    partial void OnIsPagesTabActiveChanged(bool value) => OnPropertyChanged(nameof(IsOutlineTabActive));

    partial void OnCurrentPageChanged(int value)
    {
        OnPropertyChanged(nameof(PageCounterText));
        UpdateActivePageMetadata();
        Thumbnails.UpdateSelection(value);
        if (ActivePdfTab is not null)
        {
            ActivePdfTab.CurrentPage = value;
            ActivePdfTab.UpdateMetadataBadges();
        }
        if (!_suppressPageScrollEvent && HasOpenDocument && IsPdfWorkspaceActive)
        {
            RequestScrollToPage?.Invoke(Math.Clamp(value - 1, 0, Math.Max(0, Pages.Count - 1)));
        }
    }

    partial void OnTotalPagesChanged(int value) => OnPropertyChanged(nameof(PageCounterText));

    partial void OnZoomPercentChanged(int value)
    {
        OnPropertyChanged(nameof(ZoomText));
        if (ActivePdfTab is not null)
        {
            ActivePdfTab.ZoomPercent = value;
            ActivePdfTab.UpdateMetadataBadges();
        }
        if (!_suppressZoomSync)
        {
            if (ActiveTab is not null &&
                ActiveTab is not PdfWorkspaceViewModel &&
                ActiveTab.Capabilities.HasFlag(WorkspaceCapabilities.CanZoom))
            {
                ActiveTab.ApplyZoom(value);
            }
            else
            {
                RequestTargetZoom?.Invoke(value);
            }
        }
    }

    partial void OnCursorXPtChanged(double value) => OnPropertyChanged(nameof(CoordinateText));
    partial void OnCursorYPtChanged(double value) => OnPropertyChanged(nameof(CoordinateText));

    partial void OnActiveSearchMatchIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SearchCounterText));
        OnPropertyChanged(nameof(ActiveSearchMatch));
    }

    partial void OnTotalSearchMatchesChanged(int value) => OnPropertyChanged(nameof(SearchCounterText));
    partial void OnSearchQueryChanged(string value) => _ = RunSearchAsync(value);

    partial void OnIsDarkModeChanged(bool value)
    {
        if (!_suppressThemeSync) ApplyThemeInternal(value ? _lastDarkTheme : _lastLightTheme, persist: true);
    }

    partial void OnSelectedThemeChanged(ThemePreset value)
    {
        if (!_suppressThemeSync) ApplyThemeInternal(value, persist: true);
    }

    partial void OnHasUnsavedChangesChanged(bool value)
    {
        if (ActiveTab is not null) ActiveTab.IsDirty = value;
    }

    private void ApplyThemeInternal(ThemePreset preset, bool persist)
    {
        _suppressThemeSync = true;
        try
        {
            if (preset.IsDark) _lastDarkTheme = preset;
            else _lastLightTheme = preset;

            SelectedTheme = preset;
            IsDarkMode = preset.IsDark;

            foreach (var option in ThemeOptions)
            {
                option.IsSelected = string.Equals(option.Id, preset.Id, StringComparison.OrdinalIgnoreCase);
            }

            ThemeManager.ApplyTheme(preset);
            OnPropertyChanged(nameof(SelectedThemeAccentBrush));

            if (persist) SaveSettingsSnapshot();
            RequestInvalidateCanvas?.Invoke();
        }
        finally
        {
            _suppressThemeSync = false;
        }
    }

    public void SaveSettingsSnapshot()
    {
        var settings = new UserAppSettings
        {
            ThemeId = SelectedTheme.Id,
            WindowWidth = WindowWidth >= 640 ? WindowWidth : 1360,
            WindowHeight = WindowHeight >= 480 ? WindowHeight : 860,
            IsMaximized = IsWindowMaximized,
            LeftSidebarWidth = LeftSidebarWidth >= 160 ? LeftSidebarWidth : 220,
            IsLeftPanelOpen = IsLeftPanelOpen,
            IsRightPanelOpen = IsRightPanelOpen,
            RecentFiles = RecentFiles.ToList()
        };
        ThemeManager.SaveAppSettings(settings, _settingsFilePath);
    }

    private void RecordRecentFile(string fullPath, int pageCount)
    {
        string fileName = Path.GetFileName(fullPath);
        string parent = Path.GetDirectoryName(fullPath) ?? string.Empty;
        string dateLabel = DateTime.Now.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

        for (int i = RecentFiles.Count - 1; i >= 0; i--)
        {
            if (string.Equals(RecentFiles[i].FilePath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                RecentFiles.RemoveAt(i);
            }
        }

        RecentFiles.Insert(0, new RecentFileEntry(fullPath, fileName, parent, dateLabel, pageCount));
        while (RecentFiles.Count > 8) RecentFiles.RemoveAt(RecentFiles.Count - 1);

        OnPropertyChanged(nameof(HasRecentFiles));
        SaveSettingsSnapshot();
    }

    [RelayCommand]
    private async Task OpenRecentFileAsync(RecentFileEntry? entry)
    {
        if (entry is null) return;
        if (!File.Exists(entry.FilePath))
        {
            RemoveRecentFile(entry);
            ShowErrorDialog($"File no longer exists:\n{entry.FilePath}");
            return;
        }
        await LoadFileAsync(entry.FilePath);
    }

    [RelayCommand]
    private void RemoveRecentFile(RecentFileEntry? entry)
    {
        if (entry is null) return;
        RecentFiles.Remove(entry);
        OnPropertyChanged(nameof(HasRecentFiles));
        SaveSettingsSnapshot();
    }

    public void SetZoomPercentFromViewport(int zoomPercent)
    {
        int clamped = Math.Clamp(zoomPercent, 25, 400);
        if (clamped == ZoomPercent) return;
        _suppressZoomSync = true;
        try { ZoomPercent = clamped; }
        finally { _suppressZoomSync = false; }
    }

    [RelayCommand] private void ToggleTheme() => ApplyThemeInternal(IsDarkMode ? _lastLightTheme : _lastDarkTheme, persist: true);
    [RelayCommand] private void ToggleLeftPanel() => IsLeftPanelOpen = !IsLeftPanelOpen;
    [RelayCommand] private void ToggleRightPanel() => IsRightPanelOpen = !IsRightPanelOpen;
    [RelayCommand] private void SelectPagesTab() => IsPagesTabActive = true;
    [RelayCommand] private void SelectOutlineTab() => IsPagesTabActive = false;

    [RelayCommand]
    private void ZoomIn()
    {
        int next = ZoomStops.FirstOrDefault(z => z > ZoomPercent);
        ZoomPercent = next > 0 ? next : ZoomStops[^1];
    }

    [RelayCommand]
    private void ZoomOut()
    {
        int prev = ZoomStops.LastOrDefault(z => z < ZoomPercent);
        ZoomPercent = prev > 0 ? prev : ZoomStops[0];
    }

    [RelayCommand] private void ResetZoom() => ZoomPercent = 100;
    [RelayCommand] private void FitToWidth() => RequestFitToWidth?.Invoke();
    [RelayCommand] private void FitToPage() => RequestFitToPage?.Invoke();
}
