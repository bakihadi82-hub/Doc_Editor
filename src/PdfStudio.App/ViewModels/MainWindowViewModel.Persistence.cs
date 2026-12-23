using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Editing;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoAsync()
    {
        if (ActiveTab is null) return;
        if (ActivePdfTab is not null)
        {
            if (ActivePdfTab.UndoStack.Count == 0) return;

            var current = (ActivePdfTab.WorkingFilePath, ActivePdfTab.EditPlan.Clone());
            var previous = ActivePdfTab.UndoStack.Pop();
            ActivePdfTab.RedoStack.Push(current);

            await RestoreTabSnapshotAsync(ActivePdfTab, previous);
            HasUnsavedChanges = ActivePdfTab.UndoStack.Count > 0 || ActivePdfTab.EditPlan.HasChanges;
            StatusMessage = HasUnsavedChanges ? "Undone" : "Ready";
            return;
        }

        ActiveTab.Undo();
        HasUnsavedChanges = ActiveTab.IsDirty;
        NotifyUndoRedoChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private async Task RedoAsync()
    {
        if (ActiveTab is null) return;
        if (ActivePdfTab is not null)
        {
            if (ActivePdfTab.RedoStack.Count == 0) return;

            var current = (ActivePdfTab.WorkingFilePath, ActivePdfTab.EditPlan.Clone());
            var next = ActivePdfTab.RedoStack.Pop();
            ActivePdfTab.UndoStack.Push(current);

            await RestoreTabSnapshotAsync(ActivePdfTab, next);
            HasUnsavedChanges = true;
            StatusMessage = "Redone";
            return;
        }

        ActiveTab.Redo();
        HasUnsavedChanges = ActiveTab.IsDirty;
        NotifyUndoRedoChanged();
    }

    [RelayCommand]
    private async Task SaveDocumentAsync()
    {
        if (!HasOpenDocument || ActiveTab is null) return;
        try
        {
            if (ActivePdfTab is not null)
            {
                await SaveToPathAsync(ActivePdfTab.OriginalFilePath);
                return;
            }

            if (!File.Exists(ActiveTab.OriginalFilePath) && RequestSaveFilePath is not null)
            {
                await SaveDocumentAsAsync();
                return;
            }

            await SaveActiveNonPdfTabAsync(ActiveTab.OriginalFilePath);
        }
        catch (Exception ex)
        {
            var formatted = ShowExceptionDialog(ex, "MainWindowViewModel.SaveDocumentAsync", ActiveTab.OriginalFilePath);
            StatusMessage = formatted.Title;
        }
    }

    [RelayCommand]
    private async Task SaveDocumentAsAsync()
    {
        if (!HasOpenDocument || ActiveTab is null || RequestSaveFilePath is null) return;
        string? targetPath = await RequestSaveFilePath.Invoke(ActiveTab.Title);
        if (string.IsNullOrWhiteSpace(targetPath)) return;

        try
        {
            if (ActivePdfTab is not null) await SaveToPathAsync(targetPath);
            else await SaveActiveNonPdfTabAsync(targetPath);
        }
        catch (Exception ex)
        {
            var formatted = ShowExceptionDialog(ex, "MainWindowViewModel.SaveDocumentAsAsync", targetPath);
            StatusMessage = formatted.Title;
        }
    }

    public async Task SaveToPathAsync(string targetPath, PdfSaveOptions? options = null)
    {
        if (ActiveTab is null) return;
        if (ActivePdfTab is null)
        {
            await SaveActiveNonPdfTabAsync(targetPath);
            return;
        }

        StatusMessage = $"Saving {Path.GetFileName(targetPath)}…";

        string? nextPassword = ProtectWithPassword && !string.IsNullOrWhiteSpace(DocumentPassword)
            ? DocumentPassword
            : options?.UserPassword ?? ActivePdfTab.Password;

        var effectiveOptions = options ?? new PdfSaveOptions(
            UserPassword: nextPassword,
            OwnerPassword: nextPassword,
            UseAes256: true,
            FlattenForms: FlattenFormsOnSave,
            BurnRedactions: false,
            SourcePassword: ActivePdfTab.Password);

        if (effectiveOptions.SourcePassword is null && ActivePdfTab.Password is not null)
        {
            effectiveOptions = effectiveOptions with { SourcePassword = ActivePdfTab.Password };
        }

        await _editorService.ApplyPlanAndSaveAsync(
            ActivePdfTab.WorkingFilePath,
            targetPath,
            ActivePdfTab.EditPlan,
            updatedMetadata: null,
            ct: CancellationToken.None,
            saveOptions: effectiveOptions);

        string? reopenPassword = !string.IsNullOrEmpty(effectiveOptions.UserPassword)
            ? effectiveOptions.UserPassword
            : effectiveOptions.OwnerPassword;

        BitmapCache.Clear();
        var savedPages = await _renderEngine.OpenAsync(targetPath, reopenPassword);
        var outline = await _renderEngine.GetOutlineAsync();
        var reloadedFields = effectiveOptions.FlattenForms
            ? []
            : await _editorService.ReadFormFieldsAsync(targetPath, reopenPassword);

        _loadedPdfTabId = ActivePdfTab.TabId;
        ActivePdfTab.OriginalFilePath = targetPath;
        ActivePdfTab.WorkingFilePath = targetPath;
        ActivePdfTab.Password = reopenPassword;
        ActivePdfTab.Title = Path.GetFileName(targetPath);
        ActivePdfTab.UndoStack.Clear();
        ActivePdfTab.RedoStack.Clear();
        ActivePdfTab.EditPlan.ResetFromPages(savedPages);
        ActivePdfTab.ClearTextLayoutCache();
        foreach (var field in reloadedFields) ActivePdfTab.EditPlan.FormFields.Add(field);
        ActivePdfTab.SetPdfOutline(outline);
        ActivePdfTab.RefreshFileMetadata();
        ActivePdfTab.UpdateMetadataBadges();
        NotifyUndoRedoChanged();
        SelectedAnnotation = null;

        DocumentPath = targetPath;
        DocumentTitle = ActivePdfTab.Title;
        HasUnsavedChanges = false;
        _recoveryService.ClearTabSnapshot(ActivePdfTab.TabId);
        OnPropertyChanged(nameof(ContextBarStatusText));
        OnPropertyChanged(nameof(ActiveStatusSnapshot));
        OnPropertyChanged(nameof(WindowSaveStateBadge));

        OutlineNodes.Clear();
        foreach (var node in outline) OutlineNodes.Add(node);
        RefreshActiveNavigationOutline();

        SetCurrentPageFromScroll(Math.Clamp(CurrentPage, 1, Math.Max(1, savedPages.Count)));
        RebuildPagesFromPlan();
        NotifyAnnotationStateChanged();
        SyncFormFieldsFromPlan();
        StatusMessage = string.IsNullOrEmpty(reopenPassword)
            ? $"Saved {ActivePdfTab.Title}"
            : $"Saved {ActivePdfTab.Title} (protected)";
        ShowToast("Saved");
    }

    private async Task SaveActiveNonPdfTabAsync(string targetPath)
    {
        if (ActiveTab is null) return;
        StatusMessage = $"Saving {Path.GetFileName(targetPath)}…";
        await ActiveTab.SaveAsync(targetPath);

        DocumentPath = targetPath;
        DocumentTitle = ActiveTab.Title;
        HasUnsavedChanges = ActiveTab.IsDirty;
        if (!ActiveTab.IsDirty) _recoveryService.ClearTabSnapshot(ActiveTab.TabId);
        OnPropertyChanged(nameof(ContextBarStatusText));
        OnPropertyChanged(nameof(ActiveStatusSnapshot));
        OnPropertyChanged(nameof(WindowSaveStateBadge));
        NotifyUndoRedoChanged();
        StatusMessage = $"Saved {ActiveTab.Title}";
        ShowToast("Saved");
    }

    [RelayCommand]
    private async Task ExportToPdfAsync()
    {
        if (!HasOpenDocument || ActiveTab is null || RequestSaveFilePath is null) return;
        string suggestedPdf = $"{Path.GetFileNameWithoutExtension(ActiveTab.Title)}.pdf";
        string? outputPdf = await RequestSaveFilePath.Invoke(suggestedPdf);
        if (!string.IsNullOrWhiteSpace(outputPdf)) await ExportActiveTabToPdfPathAsync(outputPdf);
    }

    public async Task ExportActiveTabToPdfPathAsync(string targetPdfPath)
    {
        if (ActiveTab is null) return;
        try
        {
            StatusMessage = $"Exporting {Path.GetFileName(targetPdfPath)}…";
            if (ActiveTab is PdfWorkspaceViewModel)
            {
                await SaveToPathAsync(targetPdfPath);
                return;
            }

            var result = await ActiveTab.ExportAsync(ExportFormat.Pdf, targetPdfPath);
            if (!result.Succeeded)
            {
                ShowErrorDialog(result.Message ?? "PDF export failed.", "Export Failed");
                return;
            }

            StatusMessage = $"Exported {Path.GetFileName(targetPdfPath)}";
            ShowToast("Exported PDF");
        }
        catch (Exception ex)
        {
            var formatted = ShowExceptionDialog(ex, "MainWindowViewModel.ExportActiveTabToPdfPathAsync", targetPdfPath);
            StatusMessage = formatted.Title;
        }
    }

    private void PushUndoSnapshot(PdfWorkspaceViewModel tab)
    {
        tab.UndoStack.Push((tab.WorkingFilePath, tab.EditPlan.Clone()));
        tab.RedoStack.Clear();
        NotifyUndoRedoChanged();
    }

    private async Task RestoreTabSnapshotAsync(PdfWorkspaceViewModel tab, (string WorkingPath, StructuralEditPlan Plan) snapshot)
    {
        if (!string.Equals(tab.WorkingFilePath, snapshot.WorkingPath, StringComparison.OrdinalIgnoreCase))
        {
            BitmapCache.Clear();
            await _renderEngine.OpenAsync(snapshot.WorkingPath, tab.Password);
            tab.WorkingFilePath = snapshot.WorkingPath;
            _loadedPdfTabId = tab.TabId;
        }

        tab.EditPlan.RestoreFrom(snapshot.Plan);
        tab.ClearTextLayoutCache();
        SelectedAnnotation = null;
        NotifyUndoRedoChanged();

        SetCurrentPageFromScroll(Math.Clamp(CurrentPage, 1, Math.Max(1, tab.EditPlan.Entries.Count)));
        RebuildPagesFromPlan();
        NotifyAnnotationStateChanged();
        SyncFormFieldsFromPlan();
    }

    private void NotifyUndoRedoChanged()
    {
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }
}
