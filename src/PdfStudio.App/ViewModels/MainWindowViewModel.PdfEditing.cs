using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Editing;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private int ResolveTargetDisplayIndex(object? parameter) => parameter switch
    {
        PageThumbnailViewModel thumb => Math.Clamp(thumb.DisplayIndex, 0, Math.Max(0, Pages.Count - 1)),
        int i => Math.Clamp(i, 0, Math.Max(0, Pages.Count - 1)),
        _ => Math.Clamp(CurrentPage - 1, 0, Math.Max(0, Pages.Count - 1))
    };

    [RelayCommand] private void RotateSelectedRight(object? parameter) => RotatePageAt(ResolveTargetDisplayIndex(parameter), +1);
    [RelayCommand] private void RotateSelectedLeft(object? parameter) => RotatePageAt(ResolveTargetDisplayIndex(parameter), -1);

    public void RotatePageAt(int displayIndex, int quarterTurnsDelta)
    {
        if (!HasOpenDocument || ActivePdfTab is null || displayIndex < 0 || displayIndex >= ActivePdfTab.EditPlan.Entries.Count)
        {
            return;
        }

        PushUndoSnapshot(ActivePdfTab);
        ActivePdfTab.EditPlan.RotateAt(displayIndex, quarterTurnsDelta);
        HasUnsavedChanges = true;
        RebuildPagesFromPlan();
        StatusMessage = $"Rotated page {displayIndex + 1}";
    }

    [RelayCommand]
    private void DeleteSelectedPage(object? parameter)
    {
        if (!HasOpenDocument || ActivePdfTab is null || Pages.Count <= 1) return;

        int targetIdx = ResolveTargetDisplayIndex(parameter);
        if (targetIdx < 0 || targetIdx >= ActivePdfTab.EditPlan.Entries.Count) return;

        PushUndoSnapshot(ActivePdfTab);
        if (!ActivePdfTab.EditPlan.DeleteAt(targetIdx))
        {
            ActivePdfTab.UndoStack.Pop();
            NotifyUndoRedoChanged();
            return;
        }

        HasUnsavedChanges = true;
        int nextPage = Math.Clamp(targetIdx + 1, 1, ActivePdfTab.EditPlan.Entries.Count);
        SetCurrentPageFromScroll(nextPage);
        RebuildPagesFromPlan();
        NotifyAnnotationStateChanged();
        SyncFormFieldsFromPlan();
        StatusMessage = $"Deleted page {targetIdx + 1}";
    }

    [RelayCommand]
    private void InsertBlankPageAfter(object? parameter)
    {
        if (!HasOpenDocument || ActivePdfTab is null || Pages.Count == 0) return;

        int targetIdx = ResolveTargetDisplayIndex(parameter);
        var refPage = Pages[targetIdx];

        PushUndoSnapshot(ActivePdfTab);
        int insertedIdx = ActivePdfTab.EditPlan.InsertBlankAfter(targetIdx, refPage.WidthPoints, refPage.HeightPoints);
        HasUnsavedChanges = true;
        SetCurrentPageFromScroll(insertedIdx + 1);
        RebuildPagesFromPlan();
        NotifyAnnotationStateChanged();
        SyncFormFieldsFromPlan();
        RequestScrollToPage?.Invoke(insertedIdx);
        StatusMessage = $"Inserted blank page {insertedIdx + 1}";
        ShowToast("Blank page inserted");
    }

    [RelayCommand]
    private async Task InsertPdfAfterAsync(object? parameter)
    {
        if (!HasOpenDocument || ActivePdfTab is null || RequestOpenMultipleFilePaths is null) return;
        int afterIdx = ResolveTargetDisplayIndex(parameter);
        var files = await RequestOpenMultipleFilePaths.Invoke();
        if (files is null || files.Count == 0) return;
        await InsertFilesAfterPageAsync(afterIdx, files);
    }

    public async Task InsertFilesAfterPageAsync(int afterDisplayIndex, IReadOnlyList<string> externalPdfPaths)
    {
        if (ActivePdfTab is null || externalPdfPaths.Count == 0 || ActivePdfTab.EditPlan.Entries.Count == 0) return;

        int clampedAfter = Math.Clamp(afterDisplayIndex, 0, ActivePdfTab.EditPlan.Entries.Count - 1);
        var opts = new PdfSaveOptions(SourcePassword: ActivePdfTab.Password);

        var headPlan = new StructuralEditPlan();
        for (int i = 0; i <= clampedAfter; i++) headPlan.Entries.Add(ActivePdfTab.EditPlan.Entries[i]);

        var tailPlan = new StructuralEditPlan();
        for (int i = clampedAfter + 1; i < ActivePdfTab.EditPlan.Entries.Count; i++) tailPlan.Entries.Add(ActivePdfTab.EditPlan.Entries[i]);

        var mergeInputs = new List<string>();
        string headPath = CreateTempPdfPath("head");
        await _editorService.ApplyPlanAndSaveAsync(ActivePdfTab.WorkingFilePath, headPath, headPlan, saveOptions: opts);
        mergeInputs.Add(headPath);
        mergeInputs.AddRange(externalPdfPaths);

        if (tailPlan.Entries.Count > 0)
        {
            string tailPath = CreateTempPdfPath("tail");
            await _editorService.ApplyPlanAndSaveAsync(ActivePdfTab.WorkingFilePath, tailPath, tailPlan, saveOptions: opts);
            mergeInputs.Add(tailPath);
        }

        string mergedWorking = CreateTempPdfPath("inserted");
        await _editorService.MergeAsync(mergeInputs, mergedWorking);

        PushUndoSnapshot(ActivePdfTab);
        BitmapCache.Clear();
        var mergedPages = await _renderEngine.OpenAsync(mergedWorking);
        _loadedPdfTabId = ActivePdfTab.TabId;
        ActivePdfTab.WorkingFilePath = mergedWorking;
        ActivePdfTab.Password = null;
        ActivePdfTab.EditPlan.ResetFromPages(mergedPages);
        ActivePdfTab.EditPlan.HasChanges = true;
        ActivePdfTab.ClearTextLayoutCache();
        HasUnsavedChanges = true;

        RebuildPagesFromPlan();
        NotifyAnnotationStateChanged();
        SyncFormFieldsFromPlan();
        StatusMessage = $"Inserted {mergedPages.Count} total pages";
        ShowToast("Inserted PDF");
    }

    [RelayCommand]
    private async Task CopyPageTextAsync()
    {
        if (!HasOpenDocument || Pages.Count == 0) return;

        string textToCopy;
        if (SelectedAnnotation is not null && !string.IsNullOrWhiteSpace(SelectedAnnotation.TextContent))
        {
            textToCopy = SelectedAnnotation.TextContent;
        }
        else
        {
            var page = Pages[Math.Clamp(CurrentPage - 1, 0, Pages.Count - 1)];
            textToCopy = page.IsBlankPage
                ? string.Empty
                : await _renderEngine.ExtractPageTextAsync(page.EffectiveSourcePageIndex);
        }

        if (string.IsNullOrWhiteSpace(textToCopy))
        {
            ShowToast("No text on page");
            return;
        }

        if (RequestCopyToClipboard is not null) await RequestCopyToClipboard.Invoke(textToCopy);
        ShowToast("Copied");
    }

    public void MovePage(int fromIndex, int toIndex)
    {
        if (!HasOpenDocument || ActivePdfTab is null || fromIndex == toIndex) return;
        if (fromIndex < 0 || fromIndex >= ActivePdfTab.EditPlan.Entries.Count || toIndex < 0 || toIndex >= ActivePdfTab.EditPlan.Entries.Count)
        {
            return;
        }

        PushUndoSnapshot(ActivePdfTab);
        if (!ActivePdfTab.EditPlan.Move(fromIndex, toIndex))
        {
            ActivePdfTab.UndoStack.Pop();
            NotifyUndoRedoChanged();
            return;
        }

        HasUnsavedChanges = true;
        SetCurrentPageFromScroll(toIndex + 1);
        RebuildPagesFromPlan();
        RequestScrollToPage?.Invoke(toIndex);
        StatusMessage = $"Moved page {fromIndex + 1} to {toIndex + 1}";
    }

    [RelayCommand]
    private async Task ExtractSelectedPageAsync(object? parameter)
    {
        if (!HasOpenDocument || ActivePdfTab is null || RequestSaveFilePath is null) return;
        int targetIdx = ResolveTargetDisplayIndex(parameter);
        string suggestedName = $"{Path.GetFileNameWithoutExtension(ActivePdfTab.Title)}_page_{targetIdx + 1}.pdf";
        string? outputPath = await RequestSaveFilePath.Invoke(suggestedName);
        if (!string.IsNullOrWhiteSpace(outputPath)) await ExtractPagesToPathAsync([targetIdx], outputPath);
    }

    public async Task ExtractPagesToPathAsync(IReadOnlyList<int> displayIndices, string outputPath)
    {
        if (ActivePdfTab is null || displayIndices.Count == 0) return;

        var subsetPlan = new StructuralEditPlan();
        foreach (int idx in displayIndices)
        {
            if (idx >= 0 && idx < ActivePdfTab.EditPlan.Entries.Count)
            {
                subsetPlan.Entries.Add(ActivePdfTab.EditPlan.Entries[idx]);
            }
        }
        if (subsetPlan.Entries.Count == 0) return;

        var opts = new PdfSaveOptions(SourcePassword: ActivePdfTab.Password);
        await _editorService.ApplyPlanAndSaveAsync(ActivePdfTab.WorkingFilePath, outputPath, subsetPlan, saveOptions: opts);
        StatusMessage = $"Extracted {subsetPlan.Entries.Count} page(s)";
    }

    [RelayCommand]
    private async Task MergeDocumentsAsync()
    {
        if (!HasOpenDocument || ActivePdfTab is null || RequestOpenMultipleFilePaths is null) return;
        var files = await RequestOpenMultipleFilePaths.Invoke();
        if (files is { Count: > 0 }) await MergeFilesIntoCurrentDocumentAsync(files);
    }

    public async Task MergeFilesIntoCurrentDocumentAsync(IReadOnlyList<string> externalPdfPaths)
    {
        if (ActivePdfTab is null || externalPdfPaths.Count == 0) return;

        string materializedCurrent = CreateTempPdfPath("staged");
        string mergedWorking = CreateTempPdfPath("merged");

        var opts = new PdfSaveOptions(SourcePassword: ActivePdfTab.Password);
        await _editorService.ApplyPlanAndSaveAsync(ActivePdfTab.WorkingFilePath, materializedCurrent, ActivePdfTab.EditPlan, saveOptions: opts);
        var inputs = new List<string>(1 + externalPdfPaths.Count) { materializedCurrent };
        inputs.AddRange(externalPdfPaths);
        await _editorService.MergeAsync(inputs, mergedWorking);

        PushUndoSnapshot(ActivePdfTab);
        BitmapCache.Clear();
        var mergedPages = await _renderEngine.OpenAsync(mergedWorking);
        ActivePdfTab.WorkingFilePath = mergedWorking;
        ActivePdfTab.Password = null;
        ActivePdfTab.EditPlan.ResetFromPages(mergedPages);
        ActivePdfTab.EditPlan.HasChanges = true;
        ActivePdfTab.ClearTextLayoutCache();
        HasUnsavedChanges = true;

        RebuildPagesFromPlan();
        NotifyAnnotationStateChanged();
        SyncFormFieldsFromPlan();
        StatusMessage = $"Merged {mergedPages.Count} pages";
    }

    private void RebuildPagesFromPlan()
    {
        if (ActivePdfTab is null) return;
        var builtPages = ActivePdfTab.EditPlan.BuildPageInfos();
        Pages.Clear();
        foreach (var p in builtPages) Pages.Add(p);

        TotalPages = Math.Max(1, builtPages.Count);
        ActivePdfTab.UpdateMetadataBadges();
        OnPropertyChanged(nameof(ContextBarStatusText));
        OnPropertyChanged(nameof(ActiveStatusSnapshot));
        UpdateActivePageMetadata();
        Thumbnails.Rebuild(builtPages, CurrentPage);
        RequestInvalidateCanvas?.Invoke();
    }

    public void UpdateThumbnailViewport(int firstVisibleIndex, int lastVisibleIndex)
        => Thumbnails.UpdateViewport(firstVisibleIndex, lastVisibleIndex);

    private void UpdateActivePageMetadata()
    {
        int idx = CurrentPage - 1;
        ActivePageSizeLabel = idx >= 0 && idx < Pages.Count
            ? $"{Pages[idx].WidthPoints:0.#} × {Pages[idx].HeightPoints:0.#}"
            : "612 × 792";
    }

    private string CreateTempPdfPath(string tag)
    {
        string path = Path.Combine(Path.GetTempPath(), $"pdfstudio_{tag}_{Guid.NewGuid():N}.pdf");
        _tempWorkingFiles.Add(path);
        return path;
    }
}
