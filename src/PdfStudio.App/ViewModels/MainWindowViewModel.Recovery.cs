using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.App.Services;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private AutoSaveRecoveryService _recoveryService = new();
    private DispatcherTimer? _autoSaveTimer;

    public bool MarkCleanShutdownOnDispose { get; set; } = true;
    public AutoSaveRecoveryService RecoveryService => _recoveryService;
    public ObservableCollection<RecoveredDraftEntry> RecoveredDrafts { get; } = [];

    public bool HasRecoveredDrafts => RecoveredDrafts.Count > 0;
    public bool IsRecoveryBannerVisible => RecoveredDrafts.Count > 0;
    public string RecoveryBannerSummary => RecoveredDrafts.Count switch
    {
        0 => string.Empty,
        1 => $"Recovered unsaved draft: {RecoveredDrafts[0].Title}",
        _ => $"Recovered {RecoveredDrafts.Count} unsaved documents from your previous session."
    };

    public void ConfigureRecoveryService(AutoSaveRecoveryService service)
    {
        _recoveryService = service;
    }

    public void CheckForRecoverableDrafts()
    {
        RecoveredDrafts.Clear();
        foreach (RecoveredDraftEntry entry in _recoveryService.FindRecoverableDrafts())
        {
            RecoveredDrafts.Add(entry);
        }
        NotifyRecoveryChanged();
    }

    public void StartAutoSaveTimer()
    {
        StopAutoSaveTimer();
        int intervalSec = Math.Clamp(AutoSaveIntervalSeconds, 15, 3600);
        _autoSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(intervalSec)
        };
        _autoSaveTimer.Tick += async (_, _) => await RunAutoSaveSnapshotAsync();
        _autoSaveTimer.Start();
    }

    public void StopAutoSaveTimer()
    {
        if (_autoSaveTimer is not null)
        {
            _autoSaveTimer.Stop();
            _autoSaveTimer = null;
        }
    }

    private void SyncAutoSaveTimerInterval()
    {
        if (_autoSaveTimer is null) return;
        _autoSaveTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(AutoSaveIntervalSeconds, 15, 3600));
    }

    public async Task<int> RunAutoSaveSnapshotAsync(CancellationToken ct = default)
    {
        return await _recoveryService.SnapshotDirtyTabsAsync(
            OpenTabs,
            commitPdfSnapshotAsync: async (pdfTab, destTempPath, token) =>
            {
                if (pdfTab.EditPlan.HasChanges && File.Exists(pdfTab.WorkingFilePath))
                {
                    await _editorService.ApplyPlanAndSaveAsync(
                        pdfTab.WorkingFilePath,
                        destTempPath,
                        pdfTab.EditPlan,
                        updatedMetadata: null,
                        ct: token,
                        saveOptions: new PdfSaveOptions(SourcePassword: pdfTab.Password));
                }
                else if (File.Exists(pdfTab.WorkingFilePath))
                {
                    File.Copy(pdfTab.WorkingFilePath, destTempPath, overwrite: true);
                }
            },
            ct: ct);
    }

    [RelayCommand]
    private async Task RestoreRecoveredDraftAsync(RecoveredDraftEntry? entry)
    {
        if (entry is null || !File.Exists(entry.SnapshotFilePath))
        {
            if (entry is not null) DiscardRecoveredDraft(entry);
            return;
        }

        try
        {
            DocumentTabViewModel? restored = await OpenRecoveredTabAsync(entry);
            if (restored is not null)
            {
                _recoveryService.DiscardDraft(entry);
                RecoveredDrafts.Remove(entry);
                NotifyRecoveryChanged();
                ShowToast($"Recovered {entry.Title}");
            }
        }
        catch (Exception ex)
        {
            ShowExceptionDialog(ex, "MainWindowViewModel.RestoreRecoveredDraftAsync", entry.SnapshotFilePath);
        }
    }

    [RelayCommand]
    private async Task RestoreAllRecoveredDraftsAsync()
    {
        foreach (RecoveredDraftEntry entry in RecoveredDrafts.ToList())
        {
            await RestoreRecoveredDraftAsync(entry);
        }
    }

    [RelayCommand]
    private void DiscardRecoveredDraft(RecoveredDraftEntry? entry)
    {
        if (entry is null) return;
        _recoveryService.DiscardDraft(entry);
        RecoveredDrafts.Remove(entry);
        NotifyRecoveryChanged();
    }

    [RelayCommand]
    private void DiscardAllRecoveredDrafts()
    {
        _recoveryService.DiscardAllDrafts();
        RecoveredDrafts.Clear();
        NotifyRecoveryChanged();
    }

    private async Task<DocumentTabViewModel?> OpenRecoveredTabAsync(RecoveredDraftEntry entry)
    {
        switch (entry.FormatKind)
        {
            case DocumentFormatKind.Pdf:
            {
                string workingCopy = CreateTempPdfPath("recovered");
                File.Copy(entry.SnapshotFilePath, workingCopy, overwrite: true);
                await LoadFileAsync(workingCopy);
                if (ActivePdfTab is not null)
                {
                    ActivePdfTab.OriginalFilePath = entry.OriginalFilePath;
                    ActivePdfTab.Title = entry.Title;
                    ActivePdfTab.IsDirty = true;
                    ActivePdfTab.EditPlan.HasChanges = true;
                    HasUnsavedChanges = true;
                    DocumentTitle = ActivePdfTab.Title;
                    DocumentPath = entry.OriginalFilePath;
                    NotifyShellStateChanged();
                    return ActivePdfTab;
                }
                return null;
            }
            case DocumentFormatKind.RichDocument:
            {
                var doc = await RichDocService.LoadFlowAsync(entry.SnapshotFilePath);
                var tab = new RichDocWorkspaceViewModel(entry.OriginalFilePath);
                tab.LoadFromFlowDocument(doc);
                tab.Title = entry.Title;
                tab.IsLoaded = true;
                tab.IsDirty = true;
                OpenTabs.Add(tab);
                RefreshFilteredOpenTabs();
                await ActivateTabAsync(tab);
                return tab;
            }
            case DocumentFormatKind.Spreadsheet:
            {
                var wb = await SpreadsheetService.LoadAsync(entry.SnapshotFilePath);
                var tab = new SpreadsheetWorkspaceViewModel(entry.OriginalFilePath);
                tab.LoadFromWorkbook(wb);
                tab.Title = entry.Title;
                tab.IsLoaded = true;
                tab.IsDirty = true;
                OpenTabs.Add(tab);
                RefreshFilteredOpenTabs();
                await ActivateTabAsync(tab);
                return tab;
            }
            case DocumentFormatKind.MarkdownText:
            {
                var loaded = await MarkdownTextService.LoadWithMetadataAsync(entry.SnapshotFilePath);
                var tab = new MarkdownTextWorkspaceViewModel(entry.OriginalFilePath);
                tab.SetInitialText(loaded.Content);
                tab.Title = entry.Title;
                tab.IsLoaded = true;
                tab.IsDirty = true;
                OpenTabs.Add(tab);
                RefreshFilteredOpenTabs();
                await ActivateTabAsync(tab);
                return tab;
            }
            case DocumentFormatKind.Image:
            {
                using var sk = await ImageDocumentService.LoadAsync(entry.SnapshotFilePath);
                var tab = new ImageWorkspaceViewModel(entry.OriginalFilePath);
                tab.LoadBitmap(sk);
                tab.Title = entry.Title;
                tab.IsLoaded = true;
                tab.IsDirty = true;
                OpenTabs.Add(tab);
                RefreshFilteredOpenTabs();
                await ActivateTabAsync(tab);
                return tab;
            }
            default:
                return null;
        }
    }

    private void NotifyRecoveryChanged()
    {
        OnPropertyChanged(nameof(HasRecoveredDrafts));
        OnPropertyChanged(nameof(IsRecoveryBannerVisible));
        OnPropertyChanged(nameof(RecoveryBannerSummary));
    }
}
