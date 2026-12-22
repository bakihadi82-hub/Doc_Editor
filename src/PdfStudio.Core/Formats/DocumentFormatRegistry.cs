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
            "#5B5FC7",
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

        var docReadOnlyCaps = WorkspaceCapabilities.HasPages | WorkspaceCapabilities.CanExportPdf |
                              WorkspaceCapabilities.CanPrint | WorkspaceCapabilities.CanSearch |
                              WorkspaceCapabilities.CanZoom;

        var legacyDocCaps = WorkspaceCapabilities.CanExportPdf | WorkspaceCapabilities.CanSearch;

        var presentationCaps = WorkspaceCapabilities.HasPages | WorkspaceCapabilities.CanExportPdf |
                               WorkspaceCapabilities.CanPrint | WorkspaceCapabilities.CanSearch |
                               WorkspaceCapabilities.CanZoom;

        var mdCaps = TextCapabilities | WorkspaceCapabilities.HasSplitPreview;

        var imgCaps = WorkspaceCapabilities.HasImageTools | WorkspaceCapabilities.CanExportPdf |
                      WorkspaceCapabilities.CanPrint | WorkspaceCapabilities.CanZoom;

        RegisterFormat(new(DocumentFormatKind.Pdf, "PDF", "#B72B2B", "PDF Document", ".pdf", pdfCaps, "PDF Documents"));

        RegisterFormat(new(DocumentFormatKind.Spreadsheet, "XLSX", "#107C41", "Excel Workbook", ".xlsx", sheetCaps, "Spreadsheets"));
        RegisterFormat(new(DocumentFormatKind.Spreadsheet, "ODS", "#107C41", "OpenDocument Spreadsheet", ".ods", sheetCaps, "Spreadsheets"));
        RegisterFormat(new(DocumentFormatKind.Spreadsheet, "CSV", "#107C41", "CSV Spreadsheet", ".csv", sheetCaps, "Spreadsheets"));
        RegisterFormat(new(DocumentFormatKind.Spreadsheet, "TSV", "#107C41", "TSV Spreadsheet", ".tsv", sheetCaps, "Spreadsheets"));
        RegisterFormat(new(DocumentFormatKind.Spreadsheet, "XLS", "#107C41", "Legacy Excel Workbook", ".xls", legacyDocCaps, "Spreadsheets"));

        RegisterFormat(new(DocumentFormatKind.RichDocument, "DOCX", "#185ABD", "Word Document", ".docx", docCaps, "Word & Rich Documents"));
        RegisterFormat(new(DocumentFormatKind.RichDocument, "ODT", "#185ABD", "OpenDocument Text", ".odt", docCaps, "Word & Rich Documents"));
        RegisterFormat(new(DocumentFormatKind.RichDocument, "RTF", "#185ABD", "Rich Text Document", ".rtf", docCaps, "Word & Rich Documents"));
        RegisterFormat(new(DocumentFormatKind.RichDocument, "EPUB", "#185ABD", "EPUB E-Book", ".epub", docReadOnlyCaps, "Word & Rich Documents"));
        RegisterFormat(new(DocumentFormatKind.RichDocument, "DOC", "#185ABD", "Legacy Word Document", ".doc", legacyDocCaps, "Word & Rich Documents"));

        RegisterFormat(new(DocumentFormatKind.Presentation, "PPTX", "#B7472A", "PowerPoint Presentation", ".pptx", presentationCaps, "Presentations"));

        RegisterFormat(new(DocumentFormatKind.MarkdownText, "MD", "#5B5FC7", "Markdown Document", ".md", mdCaps, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "HTML", "#5B5FC7", "HTML Document", ".html", mdCaps, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "HTML", "#5B5FC7", "HTML Document", ".htm", mdCaps, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "TXT", "#5B5FC7", "Plain Text", ".txt", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "JSON", "#5B5FC7", "JSON File", ".json", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "XML", "#5B5FC7", "XML File", ".xml", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "YAML", "#5B5FC7", "YAML File", ".yaml", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "YAML", "#5B5FC7", "YAML File", ".yml", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "TOML", "#5B5FC7", "TOML Config", ".toml", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "INI", "#5B5FC7", "INI Config", ".ini", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "LOG", "#5B5FC7", "Log File", ".log", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "CS", "#5B5FC7", "C# Source", ".cs", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "JS", "#5B5FC7", "JavaScript Source", ".js", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "TS", "#5B5FC7", "TypeScript Source", ".ts", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "PY", "#5B5FC7", "Python Source", ".py", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "CSS", "#5B5FC7", "CSS Stylesheet", ".css", TextCapabilities, "Markdown, Code & Text"));
        RegisterFormat(new(DocumentFormatKind.MarkdownText, "SQL", "#5B5FC7", "SQL Script", ".sql", TextCapabilities, "Markdown, Code & Text"));

        RegisterFormat(new(DocumentFormatKind.Image, "PNG", "#0F766E", "PNG Image", ".png", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "JPG", "#0F766E", "JPEG Image", ".jpg", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "JPG", "#0F766E", "JPEG Image", ".jpeg", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "WEBP", "#0F766E", "WebP Image", ".webp", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "BMP", "#0F766E", "Bitmap Image", ".bmp", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "GIF", "#0F766E", "GIF Image", ".gif", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "TIFF", "#0F766E", "TIFF Image", ".tiff", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "TIFF", "#0F766E", "TIFF Image", ".tif", imgCaps, "Images"));
        RegisterFormat(new(DocumentFormatKind.Image, "SVG", "#0F766E", "SVG Vector Image", ".svg", imgCaps, "Images"));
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
