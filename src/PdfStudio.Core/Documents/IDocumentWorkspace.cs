using PdfStudio.Core.Formats;

namespace PdfStudio.Core.Documents;

/// <summary>
/// Unified contract implemented by every document format workspace hosted inside the desktop shell.
/// </summary>
public interface IDocumentWorkspace : IAsyncDisposable
{
    Guid TabId { get; }
    string FilePath { get; }
    string DisplayName { get; }
    DocumentFormatDescriptor Format { get; }
    bool IsDirty { get; }
    bool IsReadOnly { get; }
    bool CanUndo { get; }
    bool CanRedo { get; }

    WorkspaceCapabilities Capabilities { get; }
    StatusBarSnapshot StatusSnapshot { get; }
    IReadOnlyList<OutlineNode> NavigationOutline { get; }
    SearchSummary CurrentSearchSummary { get; }

    Task LoadAsync(CancellationToken ct = default);
    Task SaveAsync(string? targetPath = null, CancellationToken ct = default);
    Task<ExportResult> ExportAsync(ExportFormat format, string targetPath, CancellationToken ct = default);
    void Undo();
    void Redo();
    void ApplyZoom(double zoomPercent);
    Task<SearchSummary> FindAsync(SearchQuery query, CancellationToken ct = default);
    void NextSearchMatch();
    void PreviousSearchMatch();
    void ClearSearch();
    Task<int> ReplaceAsync(SearchQuery query, string replacement, bool replaceAll, CancellationToken ct = default);
    IPrintableDocument? GetPrintableDocument();
}
