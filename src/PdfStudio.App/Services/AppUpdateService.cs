using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace PdfStudio.App.Services;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    NotInstalled,
    Failed
}

public sealed record UpdateCheckResult(
    UpdateCheckStatus Status,
    string CurrentVersion,
    string? AvailableVersion,
    string Message,
    object? UpdatePayload = null);

public interface IAppUpdateService
{
    string CurrentVersion { get; }
    bool IsInstalledApp { get; }
    Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default);
    Task<bool> DownloadAndApplyUpdateAsync(UpdateCheckResult checkResult, IProgress<int>? progress = null, CancellationToken ct = default);
}

/// <summary>
/// Velopack-backed auto-updater pointing at GitHub Releases with clean fallback for dev/portable builds.
/// </summary>
public sealed class VelopackUpdateService : IAppUpdateService
{
    public const string DefaultRepositoryUrl = "https://github.com/bakihadi82-hub/Doc_Editor";

    private readonly string _repositoryUrl;
    private readonly Lazy<UpdateManager?> _manager;

    public string CurrentVersion { get; }
    public bool IsInstalledApp => OperatingSystem.IsWindows() && _manager.Value?.IsInstalled == true;

    public VelopackUpdateService(string? repositoryUrl = null)
    {
        string? envUrl = Environment.GetEnvironmentVariable("PDFSTUDIO_UPDATE_URL");
        _repositoryUrl = !string.IsNullOrWhiteSpace(repositoryUrl)
            ? repositoryUrl
            : !string.IsNullOrWhiteSpace(envUrl) ? envUrl : DefaultRepositoryUrl;

        CurrentVersion = ResolveCurrentVersion();
        _manager = new Lazy<UpdateManager?>(CreateUpdateManager);
    }

    private UpdateManager? CreateUpdateManager()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            var source = new GithubSource(_repositoryUrl, null, false);
            return new UpdateManager(source);
        }
        catch
        {
            return null;
        }
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        if (!OperatingSystem.IsWindows() || _manager.Value is not { IsInstalled: true } manager)
        {
            return new UpdateCheckResult(
                UpdateCheckStatus.NotInstalled,
                CurrentVersion,
                null,
                "Running as a portable or development build. Automatic updates apply to installed releases.");
        }

        try
        {
            UpdateInfo? info = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info is null)
            {
                return new UpdateCheckResult(
                    UpdateCheckStatus.UpToDate,
                    CurrentVersion,
                    null,
                    $"You're up to date (v{CurrentVersion}).");
            }

            string targetVer = info.TargetFullRelease.Version.ToString();
            return new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                CurrentVersion,
                targetVer,
                $"Update available: v{targetVer} (current: v{CurrentVersion}).",
                UpdatePayload: info);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException(ex, "VelopackUpdateService.CheckForUpdatesAsync");
            return new UpdateCheckResult(
                UpdateCheckStatus.Failed,
                CurrentVersion,
                null,
                $"Could not check for updates: {ex.Message}");
        }
    }

    public async Task<bool> DownloadAndApplyUpdateAsync(
        UpdateCheckResult checkResult,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows() ||
            _manager.Value is not { IsInstalled: true } manager ||
            checkResult.UpdatePayload is not UpdateInfo info)
        {
            return false;
        }

        try
        {
            await manager.DownloadUpdatesAsync(info, p => progress?.Report(p), ct).ConfigureAwait(false);
            manager.ApplyUpdatesAndRestart(info.TargetFullRelease);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            CrashLogger.LogException(ex, "VelopackUpdateService.DownloadAndApplyUpdateAsync");
            return false;
        }
    }

    private static string ResolveCurrentVersion()
    {
        Assembly asm = Assembly.GetEntryAssembly() ?? typeof(VelopackUpdateService).Assembly;
        string? infoVer = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVer))
        {
            int plusIdx = infoVer.IndexOf('+');
            return plusIdx > 0 ? infoVer[..plusIdx] : infoVer;
        }

        Version? ver = asm.GetName().Version;
        if (ver is not null)
        {
            return ver.Build >= 0 ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : ver.ToString();
        }

        return "2.0.0";
    }
}
