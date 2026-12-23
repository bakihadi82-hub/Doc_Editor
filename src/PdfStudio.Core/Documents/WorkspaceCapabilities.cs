namespace PdfStudio.Core.Documents;

/// <summary>
/// Capability flags describing which shell commands, ribbon tabs, and status controls apply to a workspace.
/// </summary>
[Flags]
public enum WorkspaceCapabilities
{
    None = 0,
    CanEditText = 1 << 0,
    CanFormatRichText = 1 << 1,
    CanInsertTables = 1 << 2,
    CanInsertImages = 1 << 3,
    CanPrint = 1 << 4,
    CanExportPdf = 1 << 5,
    HasPages = 1 << 6,
    HasRulers = 1 << 7,
    HasFormulaBar = 1 << 8,
    HasPdfTools = 1 << 9,
    HasSpellCheck = 1 << 10,
    HasSplitPreview = 1 << 11,
    HasImageTools = 1 << 12,
    CanSearch = 1 << 13,
    CanReplace = 1 << 14,
    CanZoom = 1 << 15
}
