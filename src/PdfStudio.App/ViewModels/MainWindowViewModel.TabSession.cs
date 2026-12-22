using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private DocumentTabViewModel? _subscribedActiveTab;

    public PdfWorkspaceViewModel? ActivePdfTab => ActiveTab as PdfWorkspaceViewModel;
    public DocumentTabViewModel? ActiveNonPdfTab => ActiveTab is PdfWorkspaceViewModel ? null : ActiveTab;
    public SpreadsheetWorkspaceViewModel? ActiveSpreadsheetTab => ActiveTab as SpreadsheetWorkspaceViewModel;
    public RichDocWorkspaceViewModel? ActiveRichDocTab => ActiveTab as RichDocWorkspaceViewModel;
    public MarkdownTextWorkspaceViewModel? ActiveMarkdownTab => ActiveTab as MarkdownTextWorkspaceViewModel;
    public ImageWorkspaceViewModel? ActiveImageTab => ActiveTab as ImageWorkspaceViewModel;

    public bool IsPdfWorkspaceActive => ActiveTab is PdfWorkspaceViewModel;
    public bool IsSpreadsheetWorkspaceActive => ActiveTab is SpreadsheetWorkspaceViewModel;
    public bool IsRichDocWorkspaceActive => ActiveTab is RichDocWorkspaceViewModel;
    public bool IsMarkdownWorkspaceActive => ActiveTab is MarkdownTextWorkspaceViewModel;
    public bool IsImageWorkspaceActive => ActiveTab is ImageWorkspaceViewModel;
    public bool IsPdfOrImageWorkspaceActive => ActiveTab is PdfWorkspaceViewModel or ImageWorkspaceViewModel;
    public bool CanExportPdf => HasOpenDocument && ActiveTab is not null;
    public string ContextBarStatusText => ActiveTab?.ContextStatusText ?? "Ready";

    private void SetActiveTabAndNotify(DocumentTabViewModel? next)
    {
        if (_subscribedActiveTab is not null)
        {
            _subscribedActiveTab.PropertyChanged -= OnSubscribedActiveTabPropertyChanged;
            _subscribedActiveTab = null;
        }

        ActiveTab = next;

        if (next is not null)
        {
            next.PropertyChanged += OnSubscribedActiveTabPropertyChanged;
            _subscribedActiveTab = next;
        }

        NotifyWorkspacePropertiesChanged();
    }

    private void OnSubscribedActiveTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not DocumentTabViewModel changedTab || !ReferenceEquals(changedTab, ActiveTab)) return;

        switch (e.PropertyName)
        {
            case nameof(DocumentTabViewModel.IsDirty):
                HasUnsavedChanges = changedTab.IsDirty;
                break;
            case nameof(DocumentTabViewModel.CanUndo):
            case nameof(DocumentTabViewModel.CanRedo):
                NotifyUndoRedoChanged();
                break;
            case nameof(DocumentTabViewModel.ContextStatusText):
                OnPropertyChanged(nameof(ContextBarStatusText));
                OnPropertyChanged(nameof(ActiveStatusSnapshot));
                StatusMessage = changedTab.ContextStatusText;
                break;
            case nameof(DocumentTabViewModel.StatusSnapshot):
                OnPropertyChanged(nameof(ActiveStatusSnapshot));
                break;
            case nameof(DocumentTabViewModel.Capabilities):
                OnPropertyChanged(nameof(ActiveCapabilities));
                break;
            case nameof(DocumentTabViewModel.Title):
                DocumentTitle = changedTab.Title;
                break;
            case nameof(DocumentTabViewModel.OriginalFilePath):
                DocumentPath = changedTab.OriginalFilePath;
                break;
        }

        if (ActiveTab is ImageWorkspaceViewModel img && e.PropertyName == nameof(ImageWorkspaceViewModel.ZoomPercent))
        {
            _suppressZoomSync = true;
            try { ZoomPercent = img.ZoomPercent; }
            finally { _suppressZoomSync = false; }
        }
    }

    private void NotifyWorkspacePropertiesChanged()
    {
        OnPropertyChanged(nameof(ActiveWorkspace));
        OnPropertyChanged(nameof(ActiveCapabilities));
        OnPropertyChanged(nameof(ActiveStatusSnapshot));
        OnPropertyChanged(nameof(ActivePdfTab));
        OnPropertyChanged(nameof(ActiveNonPdfTab));
        OnPropertyChanged(nameof(ActiveSpreadsheetTab));
        OnPropertyChanged(nameof(ActiveRichDocTab));
        OnPropertyChanged(nameof(ActiveMarkdownTab));
        OnPropertyChanged(nameof(ActiveImageTab));
        OnPropertyChanged(nameof(IsPdfWorkspaceActive));
        OnPropertyChanged(nameof(IsSpreadsheetWorkspaceActive));
        OnPropertyChanged(nameof(IsRichDocWorkspaceActive));
        OnPropertyChanged(nameof(IsMarkdownWorkspaceActive));
        OnPropertyChanged(nameof(IsImageWorkspaceActive));
        OnPropertyChanged(nameof(IsPdfOrImageWorkspaceActive));
        OnPropertyChanged(nameof(IsPdfDarkInvertEnabled));
        OnPropertyChanged(nameof(CanExportPdf));
        OnPropertyChanged(nameof(ContextBarStatusText));
        NotifyUndoRedoChanged();
        NotifyAnnotationStateChanged();
    }

    private void WirePdfWorkspaceHandlers(PdfWorkspaceViewModel pdfTab)
    {
        pdfTab.SaveHandler = (path, _) => SaveToPathAsync(path);
        pdfTab.ExportPdfHandler = (path, _) => SaveToPathAsync(path);
        pdfTab.UndoHandler = () => _ = UndoAsync();
        pdfTab.RedoHandler = () => _ = RedoAsync();
        pdfTab.ZoomHandler = z =>
        {
            if (ReferenceEquals(ActiveTab, pdfTab))
            {
                ZoomPercent = (int)Math.Round(z);
            }
        };
        pdfTab.FindHandler = async (q, _) =>
        {
            await RunSearchAsync(q.Query);
            return new SearchSummary(TotalSearchMatches, ActiveSearchMatchIndex);
        };
        pdfTab.NextMatchHandler = NextSearchMatch;
        pdfTab.PreviousMatchHandler = PreviousSearchMatch;
        pdfTab.ClearSearchHandler = ClearSearchState;
        pdfTab.SearchSummaryProvider = () => new SearchSummary(TotalSearchMatches, ActiveSearchMatchIndex);
    }

    // --- IWorkspaceController explicit entry points ---

    public Task OpenFileAsync(string filePath, CancellationToken ct = default)
        => LoadFileAsync(filePath);

    public async Task ActivateWorkspaceAsync(IDocumentWorkspace workspace, CancellationToken ct = default)
    {
        if (workspace is DocumentTabViewModel tab)
        {
            await ActivateTabAsync(tab);
        }
    }

    public async Task CloseWorkspaceAsync(IDocumentWorkspace workspace, CancellationToken ct = default)
    {
        if (workspace is DocumentTabViewModel tab)
        {
            await CloseTabAsync(tab);
        }
    }

    public Task SaveActiveWorkspaceAsync(string? targetPath = null, CancellationToken ct = default)
        => string.IsNullOrWhiteSpace(targetPath) ? SaveDocumentAsync() : SaveToPathAsync(targetPath);

    // --- Opening, Loading, Activating & Closing Tabs ---

    [RelayCommand]
    private async Task OpenDocumentAsync()
    {
        if (RequestOpenFilePath is null) return;
        string? path = await RequestOpenFilePath.Invoke();
        if (!string.IsNullOrWhiteSpace(path))
        {
            await LoadFileAsync(path);
        }
    }

    public async Task LoadFileAsync(string filePath, string? password = null)
    {
        string fullPath = Path.GetFullPath(filePath);
        var existing = OpenTabs.FirstOrDefault(t =>
            string.Equals(t.OriginalFilePath, fullPath, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            await ActivateTabAsync(existing);
            return;
        }

        if (!_formatRegistry.IsSupportedFile(fullPath))
        {
            ShowErrorDialog($"Unsupported file format:\n{Path.GetFileName(fullPath)}");
            return;
        }

        var descriptor = _formatRegistry.Describe(fullPath);
        if (descriptor.Kind != DocumentFormatKind.Pdf)
        {
            await LoadNonPdfFileAsync(fullPath);
            return;
        }

        try
        {
            StatusMessage = $"Opening {Path.GetFileName(fullPath)}…";
            ClearSearchState();
            ClearPdfTextSelection();
            CancelInlinePdfTextEdit();
            BitmapCache.Clear();

            var pages = await _renderEngine.OpenAsync(fullPath, password);
            var outline = await _renderEngine.GetOutlineAsync();
            var fields = await _editorService.ReadFormFieldsAsync(fullPath, password);

            Modals.ClearOpenPasswordState();

            var newTab = _formatRegistry.CreateWorkspace(fullPath) as PdfWorkspaceViewModel
                ?? new PdfWorkspaceViewModel(fullPath);
            newTab.Password = password;
            newTab.IsLoaded = true;
            WirePdfWorkspaceHandlers(newTab);
            newTab.EditPlan.ResetFromPages(pages);
            foreach (var f in fields) newTab.EditPlan.FormFields.Add(f);
            newTab.SetPdfOutline(outline);
            newTab.UpdateMetadataBadges();
            OpenTabs.Add(newTab);
            RefreshFilteredOpenTabs();

            foreach (var t in OpenTabs) t.IsActive = ReferenceEquals(t, newTab);
            SetActiveTabAndNotify(newTab);
            SelectedAnnotation = null;

            OutlineNodes.Clear();
            foreach (var node in outline) OutlineNodes.Add(node);

            DocumentPath = fullPath;
            DocumentTitle = newTab.Title;
            HasOpenDocument = true;
            HasUnsavedChanges = false;
            SetCurrentPageFromScroll(1);
            NotifyUndoRedoChanged();
            RebuildPagesFromPlan();
            NotifyAnnotationStateChanged();
            SyncFormFieldsFromPlan();

            StatusMessage = $"{pages.Count} pages";
            RecordRecentFile(fullPath, pages.Count);
            RequestTabCrossfade?.Invoke();
            RequestScrollToPage?.Invoke(0);
            RequestInvalidateCanvas?.Invoke();

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                await RunSearchAsync(SearchQuery);
            }
        }
        catch (Exception ex) when (ex.Message.Contains("error code 4", StringComparison.OrdinalIgnoreCase) ||
                                   ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            Modals.BeginOpenPasswordPrompt(fullPath, password);
            StatusMessage = "Password required";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not open file: {ex.Message}";
            ShowErrorDialog($"Could not open file:\n{ex.Message}");
        }
    }

    private async Task LoadNonPdfFileAsync(string fullPath)
    {
        try
        {
            StatusMessage = $"Opening {Path.GetFileName(fullPath)}…";
            ClearSearchState();
            ClearPdfTextSelection();
            CancelInlinePdfTextEdit();

            var workspace = _formatRegistry.CreateWorkspace(fullPath);
            if (workspace is not DocumentTabViewModel tab)
            {
                throw new InvalidOperationException($"Workspace for '{Path.GetFileName(fullPath)}' must derive from DocumentTabViewModel.");
            }

            await tab.LoadAsync();
            tab.IsLoaded = true;

            OpenTabs.Add(tab);
            RefreshFilteredOpenTabs();
            await ActivateNonPdfTabAsync(tab);
            RecordRecentFile(fullPath, 1);

            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                await RunSearchAsync(SearchQuery);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not open file: {ex.Message}";
            ShowErrorDialog($"Could not open file:\n{ex.Message}");
        }
    }
}
