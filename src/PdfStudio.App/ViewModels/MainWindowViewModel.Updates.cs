using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.App.Services;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private UpdateCheckResult? _pendingUpdateResult;

    [ObservableProperty] private bool _isCheckingForUpdates;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private string _updateStatusMessage = string.Empty;
    [ObservableProperty] private bool _hasPendingUpdate;

    public string AppVersionDisplay => $"Version {_updateService.CurrentVersion}";
    public bool HasUpdateStatusMessage => !string.IsNullOrWhiteSpace(UpdateStatusMessage);
    public bool CanCheckForUpdates => !IsCheckingForUpdates && !IsDownloadingUpdate;

    partial void OnUpdateStatusMessageChanged(string value)
        => OnPropertyChanged(nameof(HasUpdateStatusMessage));

    partial void OnIsCheckingForUpdatesChanged(bool value)
        => OnPropertyChanged(nameof(CanCheckForUpdates));

    partial void OnIsDownloadingUpdateChanged(bool value)
        => OnPropertyChanged(nameof(CanCheckForUpdates));

    public void StartBackgroundUpdateCheck()
    {
        if (!_updateService.IsInstalledApp)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _updateService.CheckForUpdatesAsync().ConfigureAwait(false);
                if (result.Status == UpdateCheckStatus.UpdateAvailable)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        _pendingUpdateResult = result;
                        HasPendingUpdate = true;
                        UpdateStatusMessage = result.Message;
                        ShowToast($"Update v{result.AvailableVersion} available");
                    });
                }
            }
            catch
            {
                // Background checks must never disrupt startup.
            }
        });
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync(CancellationToken ct = default)
    {
        if (IsCheckingForUpdates || IsDownloadingUpdate)
            return;

        IsCheckingForUpdates = true;
        UpdateStatusMessage = "Checking for updates…";
        try
        {
            UpdateCheckResult result = await _updateService.CheckForUpdatesAsync(ct);
            UpdateStatusMessage = result.Message;

            if (result.Status == UpdateCheckStatus.UpdateAvailable)
            {
                _pendingUpdateResult = result;
                HasPendingUpdate = true;
                ShowToast($"Update v{result.AvailableVersion} available");
            }
            else
            {
                _pendingUpdateResult = null;
                HasPendingUpdate = false;
            }
        }
        catch (OperationCanceledException)
        {
            UpdateStatusMessage = "Update check canceled.";
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    [RelayCommand]
    private async Task InstallPendingUpdateAsync()
    {
        if (_pendingUpdateResult is null || IsDownloadingUpdate)
            return;

        IsDownloadingUpdate = true;
        UpdateStatusMessage = "Downloading update…";
        try
        {
            var progress = new Progress<int>(pct =>
            {
                UpdateStatusMessage = $"Downloading update… {Math.Clamp(pct, 0, 100)}%";
            });

            bool ok = await _updateService.DownloadAndApplyUpdateAsync(_pendingUpdateResult, progress);
            if (!ok)
            {
                UpdateStatusMessage = "Could not download or apply the update.";
            }
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }
}
