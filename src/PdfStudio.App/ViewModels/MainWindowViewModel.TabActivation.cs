using CommunityToolkit.Mvvm.Input;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private async Task ActivateTabAsync(DocumentTabViewModel tab)
    {
        if (tab is not PdfWorkspaceViewModel pdfTab)
        {
            await ActivateNonPdfTabAsync(tab);
            return;
        }

        try
        {
            ClearSearchState();
            ClearPdfTextSelection();
            CancelInlinePdfTextEdit();

            WirePdfWorkspaceHandlers(pdfTab);

            bool isSameLoadedPdf =
                _loadedPdfTabId == pdfTab.TabId &&
                _renderEngine.IsOpen &&
                pdfTab.IsLoaded &&
                Pages.Count == pdfTab.EditPlan.Entries.Count &&
                Pages.Count > 0;

            if (isSameLoadedPdf)
            {
                foreach (var t in OpenTabs) t.IsActive = ReferenceEquals(t, pdfTab);
                SetActiveTabAndNotify(pdfTab);
                SelectedAnnotation = null;

                DocumentPath = pdfTab.OriginalFilePath;
                DocumentTitle = pdfTab.Title;
                HasOpenDocument = true;
                HasUnsavedChanges = pdfTab.IsDirty;
                SetCurrentPageFromScroll(Math.Clamp(pdfTab.CurrentPage, 1, Math.Max(1, Pages.Count)));
                SetZoomPercentFromViewport(pdfTab.ZoomPercent);
                pdfTab.UpdateMetadataBadges();
                NotifyUndoRedoChanged();
                NotifyAnnotationStateChanged();
                RefreshActiveNavigationOutline();
                Thumbnails.UpdateSelection(CurrentPage);
                Thumbnails.StartLazyLoading(CurrentPage);

                StatusMessage = $"{Pages.Count} pages";
                RequestScrollToPage?.Invoke(Math.Clamp(CurrentPage - 1, 0, Math.Max(0, Pages.Count - 1)));
                RequestInvalidateCanvas?.Invoke();
                return;
            }

            BitmapCache.Clear();
            if (!pdfTab.IsLoaded && File.Exists(pdfTab.OriginalFilePath))
            {
                var pages = await _renderEngine.OpenAsync(pdfTab.OriginalFilePath, pdfTab.Password);
                var fields = await _editorService.ReadFormFieldsAsync(pdfTab.OriginalFilePath, pdfTab.Password);
                pdfTab.EditPlan.ResetFromPages(pages);
                foreach (var f in fields) pdfTab.EditPlan.FormFields.Add(f);
                pdfTab.IsLoaded = true;
            }
            else
            {
                await _renderEngine.OpenAsync(pdfTab.WorkingFilePath, pdfTab.Password);
            }

            var outline = await _renderEngine.GetOutlineAsync();
            pdfTab.SetPdfOutline(outline);
            _loadedPdfTabId = pdfTab.TabId;

            foreach (var t in OpenTabs) t.IsActive = ReferenceEquals(t, pdfTab);
            SetActiveTabAndNotify(pdfTab);
            SelectedAnnotation = null;

            OutlineNodes.Clear();
            foreach (var node in outline) OutlineNodes.Add(node);

            DocumentPath = pdfTab.OriginalFilePath;
            DocumentTitle = pdfTab.Title;
            HasOpenDocument = true;
            HasUnsavedChanges = pdfTab.IsDirty;
            SetCurrentPageFromScroll(Math.Clamp(pdfTab.CurrentPage, 1, Math.Max(1, pdfTab.EditPlan.Entries.Count)));
            SetZoomPercentFromViewport(pdfTab.ZoomPercent);
            pdfTab.UpdateMetadataBadges();
            NotifyUndoRedoChanged();
            RebuildPagesFromPlan();
            NotifyAnnotationStateChanged();
            SyncFormFieldsFromPlan();
            RefreshActiveNavigationOutline();

            StatusMessage = $"{Pages.Count} pages";
            RequestScrollToPage?.Invoke(Math.Clamp(CurrentPage - 1, 0, Math.Max(0, Pages.Count - 1)));
            RequestInvalidateCanvas?.Invoke();
        }
        catch (Exception ex)
        {
            var formatted = ShowExceptionDialog(ex, "MainWindowViewModel.ActivateTabAsync", pdfTab.OriginalFilePath);
            StatusMessage = formatted.Title;
        }
    }

    private async Task ActivateNonPdfTabAsync(DocumentTabViewModel tab)
    {
        try
        {
            ClearSearchState();
            ClearPdfTextSelection();
            CancelInlinePdfTextEdit();
            // Stop background thumbnail work only; preserve cached PDF thumbnails, pages, outline, and form fields.
            Thumbnails.Cancel();

            if (!tab.IsLoaded && File.Exists(tab.OriginalFilePath))
            {
                await tab.LoadAsync();
                tab.IsLoaded = true;
            }

            foreach (var t in OpenTabs) t.IsActive = ReferenceEquals(t, tab);
            SetActiveTabAndNotify(tab);
            SelectedAnnotation = null;

            DocumentPath = tab.OriginalFilePath;
            DocumentTitle = tab.Title;
            HasOpenDocument = true;
            HasUnsavedChanges = tab.IsDirty;
            StatusMessage = tab.ContextStatusText;

            if (tab is ImageWorkspaceViewModel img)
            {
                SetZoomPercentFromViewport(img.ZoomPercent);
            }

            RefreshActiveNavigationOutline();
        }
        catch (Exception ex)
        {
            var formatted = ShowExceptionDialog(ex, "MainWindowViewModel.ActivateNonPdfTabAsync", tab.OriginalFilePath);
            StatusMessage = formatted.Title;
        }
    }

    [RelayCommand]
    private async Task CloseActiveTabAsync()
    {
        if (ActiveTab is not null) await CloseTabAsync(ActiveTab);
    }

    [RelayCommand]
    private async Task CloseTabAsync(DocumentTabViewModel? tab)
    {
        if (tab is null || OpenTabs.IndexOf(tab) < 0) return;
        if (PromptOnDirtyTabClose && tab.IsDirty)
        {
            Modals.BeginCloseConfirmation(tab);
            return;
        }
        await CloseTabForceAsync(tab);
    }

    private async Task CloseTabForceAsync(DocumentTabViewModel tab)
    {
        int idx = OpenTabs.IndexOf(tab);
        if (idx < 0) return;

        bool wasActive = ReferenceEquals(tab, ActiveTab);
        bool wasLoadedPdf = tab is PdfWorkspaceViewModel closedPdf && _loadedPdfTabId == closedPdf.TabId;

        RecordClosedTab(tab);
        _recoveryService.ClearTabSnapshot(tab.TabId);
        OpenTabs.RemoveAt(idx);
        await tab.DisposeAsync();
        RefreshFilteredOpenTabs();

        if (wasLoadedPdf)
        {
            _loadedPdfTabId = null;
            Thumbnails.Cancel();
            Thumbnails.DisposeAll();
            BitmapCache.Clear();
            Pages.Clear();
            OutlineNodes.Clear();
            FormFields.Clear();
            if (OpenTabs.Count == 0 || !wasActive)
            {
                await _renderEngine.CloseAsync();
            }
        }

        if (!wasActive) return;

        if (OpenTabs.Count > 0)
        {
            await ActivateTabAsync(OpenTabs[Math.Clamp(idx, 0, OpenTabs.Count - 1)]);
            return;
        }

        SetActiveTabAndNotify(null);
        SelectedAnnotation = null;
        ClearPdfTextSelection();
        CancelInlinePdfTextEdit();
        Thumbnails.Cancel();
        ClearSearchState();
        BitmapCache.Clear();
        await _renderEngine.CloseAsync();
        Thumbnails.DisposeAll();
        Pages.Clear();
        OutlineNodes.Clear();
        FormFields.Clear();
        ActiveNavigationOutline.Clear();
        DocumentPath = null;
        DocumentTitle = "No file open";
        TotalPages = 1;
        SetCurrentPageFromScroll(1);
        HasOpenDocument = false;
        HasUnsavedChanges = false;
        NotifyUndoRedoChanged();
        NotifyAnnotationStateChanged();
        NotifyShellStateChanged();
        OnPropertyChanged(nameof(HasFormFields));
        StatusMessage = "Ready";
        RequestInvalidateCanvas?.Invoke();
    }
}
