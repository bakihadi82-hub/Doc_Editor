using PdfStudio.Core.Documents;

namespace PdfStudio.Core.Formats;

/// <summary>
/// Registry mapping file extensions to format descriptors and workspace factories.
/// </summary>
public interface IDocumentFormatRegistry
{
    IReadOnlyList<DocumentFormatDescriptor> RegisteredFormats { get; }
    IReadOnlyList<string> SupportedExtensions { get; }

    void RegisterFormat(DocumentFormatDescriptor descriptor);
    void RegisterWorkspaceFactory(DocumentFormatKind kind, Func<string, IDocumentWorkspace> factory);

    bool IsSupportedFile(string? filePath);
    DocumentFormatDescriptor Describe(string? filePath);
    bool TryDescribe(string? filePath, out DocumentFormatDescriptor? descriptor);
    bool TryCreateWorkspace(string filePath, out IDocumentWorkspace? workspace);
    IDocumentWorkspace CreateWorkspace(string filePath);
}
