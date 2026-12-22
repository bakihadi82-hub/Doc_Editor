using System.Text.Json;
using PdfStudio.App.ViewModels;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.Services;

public sealed record RecoveredDraftEntry(
    string SessionId,
    Guid TabId,
    string OriginalFilePath,
    string Title,
    DocumentFormatKind FormatKind,
    string SnapshotFilePath,
    DateTime SavedAtUtc);

public sealed class RecoveryManifest
{
    public string SessionId { get; set; } = string.Empty;
    public bool CleanShutdown { get; set; }
    public List<RecoveredDraftEntry> Entries { get; set; } = [];
}

/// <summary>
/// Periodically snapshots dirty open tabs into %LocalAppData%\PdfStudio\Recovery\&lt;sessionId&gt;\
/// and discovers unrecovered drafts after an unclean exit.
/// </summary>
public sealed class AutoSaveRecoveryService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _rootDirectory;
    private readonly string _sessionId;
    private readonly string _sessionDirectory;
    private readonly string _manifestPath;
    private readonly object _lock = new();
    private readonly Dictionary<Guid, RecoveredDraftEntry> _activeEntries = new();

    public string RootDirectory => _rootDirectory;
    public string SessionId => _sessionId;
    public string SessionDirectory => _sessionDirectory;

    public AutoSaveRecoveryService(string? rootDirectory = null, string? sessionId = null)
    {
        _rootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PdfStudio", "Recovery")
            : rootDirectory;
        _sessionId = string.IsNullOrWhiteSpace(sessionId) ? Guid.NewGuid().ToString("N") : sessionId;
        _sessionDirectory = Path.Combine(_rootDirectory, _sessionId);
        _manifestPath = Path.Combine(_sessionDirectory, "manifest.json");
    }

    public async Task<int> SnapshotDirtyTabsAsync(
        IEnumerable<DocumentTabViewModel> tabs,
        Func<PdfWorkspaceViewModel, string, CancellationToken, Task>? commitPdfSnapshotAsync = null,
        CancellationToken ct = default)
    {
        var dirtyList = tabs.Where(t => t.IsDirty && !t.IsReadOnly).ToList();
        var dirtyIds = dirtyList.Select(t => t.TabId).ToHashSet();

        // Drop snapshots for tabs that are now clean or closed.
        List<Guid> staleIds;
        lock (_lock)
        {
            staleIds = _activeEntries.Keys.Where(id => !dirtyIds.Contains(id)).ToList();
        }
        foreach (Guid staleId in staleIds)
        {
            ClearTabSnapshot(staleId);
        }

        if (dirtyList.Count == 0)
            return 0;

        Directory.CreateDirectory(_sessionDirectory);
        int written = 0;

        foreach (DocumentTabViewModel tab in dirtyList)
        {
            ct.ThrowIfCancellationRequested();
            string ext = ChooseSnapshotExtension(tab);
            string snapshotPath = Path.Combine(_sessionDirectory, $"{tab.TabId:N}{ext}");

            bool saved = await TryWriteTabSnapshotAsync(tab, snapshotPath, commitPdfSnapshotAsync, ct).ConfigureAwait(false);
            if (!saved)
                continue;

            var entry = new RecoveredDraftEntry(
                SessionId: _sessionId,
                TabId: tab.TabId,
                OriginalFilePath: tab.OriginalFilePath,
                Title: tab.Title,
                FormatKind: tab.FormatKind,
                SnapshotFilePath: snapshotPath,
                SavedAtUtc: DateTime.UtcNow);

            lock (_lock)
            {
                _activeEntries[tab.TabId] = entry;
            }
            written++;
        }

        WriteCurrentManifest(cleanShutdown: false);
        return written;
    }

    public void ClearTabSnapshot(Guid tabId)
    {
        RecoveredDraftEntry? removed = null;
        lock (_lock)
        {
            if (_activeEntries.Remove(tabId, out var entry))
            {
                removed = entry;
            }
        }

        if (removed is not null)
        {
            TryDeleteFile(removed.SnapshotFilePath);
            if (Directory.Exists(_sessionDirectory))
            {
                WriteCurrentManifest(cleanShutdown: false);
            }
        }
    }

    public void MarkCleanShutdown()
    {
        lock (_lock)
        {
            _activeEntries.Clear();
        }

        try
        {
            if (Directory.Exists(_sessionDirectory))
            {
                Directory.Delete(_sessionDirectory, recursive: true);
            }
        }
        catch
        {
            // Fall back to marking manifest clean if a handle is transiently held.
            try
            {
                Directory.CreateDirectory(_sessionDirectory);
                WriteCurrentManifest(cleanShutdown: true);
            }
            catch
            {
                // Ignore shutdown cleanup errors.
            }
        }
    }

    public IReadOnlyList<RecoveredDraftEntry> FindRecoverableDrafts()
    {
        if (!Directory.Exists(_rootDirectory))
            return [];

        var results = new List<RecoveredDraftEntry>();
        foreach (string dir in Directory.EnumerateDirectories(_rootDirectory))
        {
            string dirName = Path.GetFileName(dir);
            if (string.Equals(dirName, _sessionId, StringComparison.OrdinalIgnoreCase))
                continue;

            string manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath))
                continue;

            RecoveryManifest? manifest = TryReadManifest(manifestPath);
            if (manifest is null || manifest.CleanShutdown)
                continue;

            foreach (RecoveredDraftEntry entry in manifest.Entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.SnapshotFilePath) && File.Exists(entry.SnapshotFilePath))
                {
                    results.Add(entry);
                }
            }
        }

        return results.OrderByDescending(e => e.SavedAtUtc).ToList();
    }

    public void DiscardDraft(RecoveredDraftEntry entry)
    {
        if (entry is null) return;
        TryDeleteFile(entry.SnapshotFilePath);

        string sessionDir = Path.Combine(_rootDirectory, entry.SessionId);
        string manifestPath = Path.Combine(sessionDir, "manifest.json");
        if (!File.Exists(manifestPath))
            return;

        RecoveryManifest? manifest = TryReadManifest(manifestPath);
        if (manifest is null)
            return;

        manifest.Entries.RemoveAll(e => e.TabId == entry.TabId);
        if (manifest.Entries.Count == 0)
        {
            TryDeleteDirectory(sessionDir);
        }
        else
        {
            WriteManifestAtomic(manifestPath, manifest);
        }
    }

    public void DiscardAllDrafts()
    {
        foreach (RecoveredDraftEntry entry in FindRecoverableDrafts())
        {
            TryDeleteFile(entry.SnapshotFilePath);
        }

        if (!Directory.Exists(_rootDirectory))
            return;

        foreach (string dir in Directory.EnumerateDirectories(_rootDirectory))
        {
            string dirName = Path.GetFileName(dir);
            if (string.Equals(dirName, _sessionId, StringComparison.OrdinalIgnoreCase))
                continue;
            TryDeleteDirectory(dir);
        }
    }

    private static string ChooseSnapshotExtension(DocumentTabViewModel tab)
    {
        string ext = Path.GetExtension(tab.OriginalFilePath).ToLowerInvariant();
        return tab switch
        {
            PdfWorkspaceViewModel => ".pdf",
            RichDocWorkspaceViewModel => ext is ".odt" or ".rtf" ? ext : ".docx",
            SpreadsheetWorkspaceViewModel => ext is ".ods" or ".csv" or ".tsv" ? ext : ".xlsx",
            MarkdownTextWorkspaceViewModel => string.IsNullOrEmpty(ext) ? ".md" : ext,
            ImageWorkspaceViewModel => ".png",
            _ => ".bin"
        };
    }

    private static async Task<bool> TryWriteTabSnapshotAsync(
        DocumentTabViewModel tab,
        string snapshotPath,
        Func<PdfWorkspaceViewModel, string, CancellationToken, Task>? commitPdfSnapshotAsync,
        CancellationToken ct)
    {
        string tempPath = snapshotPath + ".tmp";
        try
        {
            switch (tab)
            {
                case PdfWorkspaceViewModel pdfTab:
                    if (commitPdfSnapshotAsync is not null)
                    {
                        await commitPdfSnapshotAsync(pdfTab, tempPath, ct).ConfigureAwait(false);
                    }
                    else if (!string.IsNullOrWhiteSpace(pdfTab.WorkingFilePath) && File.Exists(pdfTab.WorkingFilePath))
                    {
                        File.Copy(pdfTab.WorkingFilePath, tempPath, overwrite: true);
                    }
                    else
                    {
                        return false;
                    }
                    if (!File.Exists(tempPath)) return false;
                    File.Move(tempPath, snapshotPath, overwrite: true);
                    return true;

                case RichDocWorkspaceViewModel richDoc:
                    await RichDocService.SaveFlowAtomicAsync(snapshotPath, richDoc.Document.Clone(includeBaselines: true), ct).ConfigureAwait(false);
                    return File.Exists(snapshotPath);

                case SpreadsheetWorkspaceViewModel sheet:
                    await SpreadsheetService.SaveAtomicAsync(tab.OriginalFilePath, snapshotPath, sheet.BuildWorkbookData(), ct).ConfigureAwait(false);
                    return File.Exists(snapshotPath);

                case MarkdownTextWorkspaceViewModel md:
                    await MarkdownTextService.SaveAtomicAsync(snapshotPath, md.TextContent, md.EncodingName, md.LineEnding, ct).ConfigureAwait(false);
                    return File.Exists(snapshotPath);

                case ImageWorkspaceViewModel img when img.CurrentBitmap is not null:
                    byte[] bytes = ImageDocumentService.EncodeBytes(img.CurrentBitmap, ".png");
                    await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
                    File.Move(tempPath, snapshotPath, overwrite: true);
                    return true;

                default:
                    return false;
            }
        }
        catch
        {
            TryDeleteFile(tempPath);
            return false;
        }
    }

    private void WriteCurrentManifest(bool cleanShutdown)
    {
        RecoveryManifest manifest;
        lock (_lock)
        {
            manifest = new RecoveryManifest
            {
                SessionId = _sessionId,
                CleanShutdown = cleanShutdown,
                Entries = _activeEntries.Values.ToList()
            };
        }

        WriteManifestAtomic(_manifestPath, manifest);
    }

    private static void WriteManifestAtomic(string path, RecoveryManifest manifest)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        string tempPath = path + ".tmp";
        string json = JsonSerializer.Serialize(manifest, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, path, overwrite: true);
    }

    private static RecoveryManifest? TryReadManifest(string path)
    {
        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<RecoveryManifest>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }
}
