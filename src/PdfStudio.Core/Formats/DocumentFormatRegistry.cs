using PdfStudio.Core.Documents;

namespace PdfStudio.Core.Formats;

/// <summary>
/// Thread-safe default implementation of <see cref="IDocumentFormatRegistry"/>.
/// </summary>
public sealed class DocumentFormatRegistry : IDocumentFormatRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DocumentFormatDescriptor> _formats = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DocumentFormatDescriptor> _orderedFormats = [];
    private readonly Dictionary<DocumentFormatKind, Func<string, IDocumentWorkspace>> _factories = [];

    public static DocumentFormatRegistry Default { get; } = new();

    public DocumentFormatRegistry(bool registerBuiltInFormats = true)
    {
        if (registerBuiltInFormats)
        {
            RegisterBuiltInFormats();
        }
    }

    public IReadOnlyList<DocumentFormatDescriptor> RegisteredFormats
    {
        get
        {
            lock (_gate)
            {
                return [.. _orderedFormats];
            }
        }
    }

    public IReadOnlyList<string> SupportedExtensions
    {
        get
        {
            lock (_gate)
            {
                return _orderedFormats.Select(f => f.Extension).ToArray();
            }
        }
    }

    public void RegisterFormat(DocumentFormatDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        string ext = NormalizeExtension(descriptor.Extension);
        var normalized = descriptor with { Extension = ext };

        lock (_gate)
        {
            if (_formats.TryGetValue(ext, out var existing))
            {
                int idx = _orderedFormats.IndexOf(existing);
                if (idx >= 0)
                {
                    _orderedFormats[idx] = normalized;
                }
            }
            else
            {
                _orderedFormats.Add(normalized);
            }
            _formats[ext] = normalized;
        }
    }

    public void RegisterWorkspaceFactory(DocumentFormatKind kind, Func<string, IDocumentWorkspace> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        lock (_gate)
        {
            _factories[kind] = factory;
        }
    }

    public bool IsSupportedFile(string? filePath) => TryDescribe(filePath, out _);

    public bool TryDescribe(string? filePath, out DocumentFormatDescriptor? descriptor)
    {
        descriptor = null;
        if (string.IsNullOrWhiteSpace(filePath)) return false;

        string ext = NormalizeExtension(Path.GetExtension(filePath));
        if (string.IsNullOrEmpty(ext)) return false;

        lock (_gate)
        {
            return _formats.TryGetValue(ext, out descriptor);
        }
    }

    public DocumentFormatDescriptor Describe(string? filePath)
    {
        if (TryDescribe(filePath, out var descriptor) && descriptor is not null)
        {
            return descriptor;
        }

        string ext = string.IsNullOrWhiteSpace(filePath) ? string.Empty : NormalizeExtension(Path.GetExtension(filePath));
        return new DocumentFormatDescriptor(
            DocumentFormatKind.MarkdownText,
            "TXT",
            "#F59E0B",
            "Text File",
            ext,
            TextCapabilities,
            "Markdown, Code & Text");
    }

    public bool TryCreateWorkspace(string filePath, out IDocumentWorkspace? workspace)
    {
        workspace = null;
        if (!TryDescribe(filePath, out var descriptor) || descriptor is null)
        {
            return false;
        }

        Func<string, IDocumentWorkspace>? factory;
        lock (_gate)
        {
            _factories.TryGetValue(descriptor.Kind, out factory);
        }

        if (factory is null) return false;
        workspace = factory(filePath);
        return true;
    }

    public IDocumentWorkspace CreateWorkspace(string filePath)
    {
        if (!TryDescribe(filePath, out var descriptor) || descriptor is null)
        {
            throw new NotSupportedException($"Unsupported file format: {Path.GetFileName(filePath)}");
        }

        Func<string, IDocumentWorkspace>? factory;
        lock (_gate)
        {
            _factories.TryGetValue(descriptor.Kind, out factory);
        }

        if (factory is null)
        {
            throw new NotSupportedException($"No workspace factory registered for format kind: {descriptor.Kind}");
        }

        return factory(filePath);
    }

    private void RegisterBuiltInFormats()
    {
        var pdfCaps = WorkspaceCapabilities.HasPages | WorkspaceCapabilities.HasPdfTools |
                      WorkspaceCapabilities.CanExportPdf | WorkspaceCapabilities.CanPrint |
                      WorkspaceCapabilities.CanSearch | WorkspaceCapabilities.CanZoom;

        var sheetCaps = WorkspaceCapabilities.CanEditText | WorkspaceCapabilities.HasFormulaBar |
                        WorkspaceCapabilities.CanExportPdf | WorkspaceCapabilities.CanPrint |
                        WorkspaceCapabilities.CanSearch | WorkspaceCapabilities.CanReplace;

        var docCaps = WorkspaceCapabilities.CanEditText | WorkspaceCapabilities.CanFormatRichText |
                      WorkspaceCapabilities.CanInsertTables | WorkspaceCapabilities.CanExportPdf |
                      WorkspaceCapabilities.CanPrint | WorkspaceCapabilities.CanSearch |
                      WorkspaceCapabilities.CanReplace;

        var mdCaps = TextCapabilities | WorkspaceCapabilities.HasSplitPreview;

        var imgCaps = WorkspaceCapabilities.HasImageTools | WorkspaceCapabilities.CanExportPdf |
                      WorkspaceCapabilities.CanPrint | WorkspaceCapabilities.CanZoom;

        RegisterFormat(new(DocumentFormatKind.Pdf, "PDF", "#EF4444", "PDF Document", ".pdf", pdfCaps, "PDF Documents"));
        RegisterFormat(new(DocumentFormatKind.Spreadsheet, "XLSX", "#10B981", "Excel Workbook", ".xlsx", sheetCaps, "Spreadsheets"));
        RegisterFormat(new(DocumentFormatKind.Spreadsheet, "CSV", "#10B981", "CSV Spreadsheet", ".csv", sheetCaps, "Spreadsheets"));
        RegisterFormat(new(DocumentFormatKind.Spreadsheet, "TSV", "#10B981", "TSV Spreadsheet", ".tsv", sheetCaps, "Spreadsheets"));
        RegisterFormat(new(DocumentFormatKind.RichDocument, "DOCX", "#3B82F6", "Word Document", ".docx", docCaps, "Word Documents"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "MD", "#A855F7", "Markdown Document", ".md", mdCaps, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "TXT", "#F59E0B", "Plain Text", ".txt", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "JSON", "#A855F7", "JSON File", ".json", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "XML", "#A855F7", "XML File", ".xml", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "LOG", "#F59E0B", "Log File", ".log", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.Image, "PNG", "#14B8A6", "PNG Image", ".png", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "JPG", "#14B8A6", "JPEG Image", ".jpg", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "JPG", "#14B8A6", "JPEG Image", ".jpeg", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "WEBP", "#14B8A6", "WebP Image", ".webp", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "BMP", "#14B8A6", "Bitmap Image", ".bmp", imgCaps, "Images"));
    }

    private const WorkspaceCapabilities TextCapabilities =
        WorkspaceCapabilities.CanEditText |
        WorkspaceCapabilities.CanExportPdf |
        WorkspaceCapabilities.CanPrint |
        WorkspaceCapabilities.CanSearch |
        WorkspaceCapabilities.CanReplace;

    private static string NormalizeExtension(string? ext)
    {
        if (string.IsNullOrWhiteSpace(ext)) return string.Empty;
        string trimmed = ext.Trim().ToLowerInvariant();
        return trimmed.StartsWith('.') ? trimmed : $".{trimmed}";
    }
}
