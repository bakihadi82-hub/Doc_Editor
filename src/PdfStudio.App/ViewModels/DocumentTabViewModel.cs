using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public sealed record BreadcrumbSegment(string Label, string FullPath, bool IsLast);

public abstract partial class DocumentTabViewModel : ObservableObject, IDocumentWorkspace
{
    public Guid TabId { get; } = Guid.NewGuid();
    public DocumentFormatKind FormatKind { get; }

    public string FilePath => OriginalFilePath;
    public string DisplayName => Title;
    public DocumentFormatDescriptor Format { get; private set; }

    [ObservableProperty]
    private string _originalFilePath;

    [ObservableProperty]
    private string _workingFilePath;

    [ObservableProperty]
    private string _title;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isPinned;

    [ObservableProperty]
    private double _tabPillWidth = 210;

    [ObservableProperty]
    private bool _isReadOnly;

    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    private string _formatBadgeText = "DOC";

    [ObservableProperty]
    private string _formatDisplayName = "Document";

    [ObservableProperty]
    private string _formatColorHex = "#185ABD";

    [ObservableProperty]
    private IBrush _formatBadgeBrush = new SolidColorBrush(Color.Parse("#185ABD"));

    [ObservableProperty]
    private IBrush _formatBadgeBackgroundBrush = new SolidColorBrush(Color.FromArgb(24, 24, 90, 189));

    public string FormatIconGeometryKey => FormatKind switch
    {
        DocumentFormatKind.Pdf => "IconPdfDoc",
        DocumentFormatKind.RichDocument => "IconWordDoc",
        DocumentFormatKind.Spreadsheet => "IconSpreadsheetDoc",
        DocumentFormatKind.Image => "IconImageDoc",
        _ => "IconMarkdownDoc"
    };

    [ObservableProperty]
    private string _microMetadataBadge = string.Empty;

    [ObservableProperty]
    private string _contextStatusText = string.Empty;

    [ObservableProperty]
    private string _fileSizeDisplay = "—";

    [ObservableProperty]
    private string _lastModifiedDisplay = "—";

    public ObservableCollection<BreadcrumbSegment> BreadcrumbSegments { get; } = [];

    public abstract bool CanUndo { get; }
    public abstract bool CanRedo { get; }
    public abstract WorkspaceCapabilities Capabilities { get; }

    public virtual StatusBarSnapshot StatusSnapshot =>
        new(string.IsNullOrWhiteSpace(ContextStatusText) ? "Ready" : ContextStatusText, FormatLabel: FormatBadgeText);

    public virtual IReadOnlyList<OutlineNode> NavigationOutline => [];
    public virtual SearchSummary CurrentSearchSummary => SearchSummary.Empty;

    public bool HasMicroMetadata => !string.IsNullOrWhiteSpace(MicroMetadataBadge);

    protected DocumentTabViewModel(string filePath, DocumentFormatKind formatKind)
    {
        FormatKind = formatKind;
        _originalFilePath = filePath;
        _workingFilePath = filePath;
        _title = string.IsNullOrWhiteSpace(filePath) ? "Untitled" : Path.GetFileName(filePath);
        Format = DocumentFormatRegistry.Default.Describe(filePath);
        RefreshFileMetadata();
    }

    partial void OnOriginalFilePathChanged(string value)
    {
        Title = string.IsNullOrWhiteSpace(value) ? "Untitled" : Path.GetFileName(value);
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(DisplayName));
        RefreshFileMetadata();
    }

    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(DisplayName));

    partial void OnContextStatusTextChanged(string value) => OnPropertyChanged(nameof(StatusSnapshot));

    partial void OnMicroMetadataBadgeChanged(string value)
    {
        OnPropertyChanged(nameof(HasMicroMetadata));
    }

    public void RefreshFileMetadata()
    {
        var desc = DocumentFormatRegistry.Default.Describe(OriginalFilePath);
        Format = desc;
        OnPropertyChanged(nameof(Format));
        OnPropertyChanged(nameof(FormatIconGeometryKey));
        FormatBadgeText = desc.BadgeText;
        FormatDisplayName = desc.DisplayName;
        FormatColorHex = desc.ColorHex;

        if (Color.TryParse(desc.ColorHex, out var color))
        {
            FormatBadgeBrush = new SolidColorBrush(color);
            FormatBadgeBackgroundBrush = new SolidColorBrush(Color.FromArgb(24, color.R, color.G, color.B));
        }

        if (!string.IsNullOrWhiteSpace(OriginalFilePath) && File.Exists(OriginalFilePath))
        {
            try
            {
                var info = new FileInfo(OriginalFilePath);
                FileSizeDisplay = DocumentFormatHelper.FormatFileSize(info.Length);
                LastModifiedDisplay = info.LastWriteTime.ToString("MMM d, yyyy • HH:mm");
                IsReadOnly = info.IsReadOnly;
            }
            catch
            {
                FileSizeDisplay = "—";
                LastModifiedDisplay = "—";
                IsReadOnly = false;
            }
        }
        else
        {
            FileSizeDisplay = "Unsaved buffer";
            LastModifiedDisplay = "Not saved to disk";
            IsReadOnly = false;
        }

        RebuildBreadcrumbs();
    }

    private void RebuildBreadcrumbs()
    {
        BreadcrumbSegments.Clear();
        if (string.IsNullOrWhiteSpace(OriginalFilePath)) return;

        try
        {
            string full = Path.GetFullPath(OriginalFilePath);
            string? root = Path.GetPathRoot(full);
            string remainder = string.IsNullOrEmpty(root) ? full : full[root.Length..];
            var parts = remainder.Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);

            string running = root?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? string.Empty;
            if (!string.IsNullOrEmpty(root))
            {
                string driveLabel = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                BreadcrumbSegments.Add(new BreadcrumbSegment(driveLabel, root, parts.Length == 0));
            }

            // Show up to last 4 directory parts + filename to keep context bar crisp
            int startIdx = Math.Max(0, parts.Length - 4);
            for (int i = 0; i < parts.Length; i++)
            {
                running = string.IsNullOrEmpty(running)
                    ? parts[i]
                    : $"{running}{Path.DirectorySeparatorChar}{parts[i]}";

                if (i < startIdx) continue;
                bool isLast = i == parts.Length - 1;
                BreadcrumbSegments.Add(new BreadcrumbSegment(parts[i], running, isLast));
            }
        }
        catch
        {
            BreadcrumbSegments.Add(new BreadcrumbSegment(Title, OriginalFilePath, true));
        }
    }

    public virtual Task LoadAsync(CancellationToken ct = default) => Task.CompletedTask;
    public virtual Task SaveAsync(string? targetPath = null, CancellationToken ct = default) => Task.CompletedTask;

    public virtual Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default)
        => Task.FromResult(new ExportResult(false, targetPath, $"Export to {format} is not supported for {FormatDisplayName}."));

    public virtual void Undo() { }
    public virtual void Redo() { }
    public virtual void ApplyZoom(double zoomPercent) { }

    public virtual Task<SearchSummary> FindAsync(SearchQuery query, CancellationToken ct = default)
        => Task.FromResult(SearchSummary.Empty);

    public virtual void NextSearchMatch() { }
    public virtual void PreviousSearchMatch() { }
    public virtual void ClearSearch() { }

    public virtual Task<int> ReplaceAsync(SearchQuery query, string replacement, bool replaceAll, CancellationToken ct = default)
        => Task.FromResult(0);

    public virtual IPrintableDocument? GetPrintableDocument() => null;

    public virtual DocumentTabViewModel? CreateDuplicate(string copyPath, Func<string, string>? createTempFilePath = null)
        => null;

    public virtual ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
