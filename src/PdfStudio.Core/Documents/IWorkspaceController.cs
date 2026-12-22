namespace PdfStudio.Core.Documents;

/// <summary>
/// Shell-level workspace lifecycle coordinator implemented by MainWindowViewModel.
/// </summary>
public interface IWorkspaceController
{
    IDocumentWorkspace? ActiveWorkspace { get; }
    IReadOnlyList<IDocumentWorkspace> OpenWorkspaces { get; }
    WorkspaceCapabilities ActiveCapabilities { get; }
    StatusBarSnapshot ActiveStatusSnapshot { get; }

    Task OpenFileAsync(string filePath, CancellationToken ct = default);
    Task ActivateWorkspaceAsync(IDocumentWorkspace workspace, CancellationToken ct = default);
    Task CloseWorkspaceAsync(IDocumentWorkspace workspace, CancellationToken ct = default);
    Task SaveActiveWorkspaceAsync(string? targetPath = null, CancellationToken ct = default);
}
