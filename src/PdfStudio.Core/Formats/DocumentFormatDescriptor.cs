using PdfStudio.Core.Documents;

namespace PdfStudio.Core.Formats;

/// <summary>
/// Describes a supported document format extension, UI identity, and default workspace capabilities.
/// </summary>
public sealed record DocumentFormatDescriptor(
    DocumentFormatKind Kind,
    string BadgeText,
    string ColorHex,
    string DisplayName,
    string Extension,
    WorkspaceCapabilities DefaultCapabilities = WorkspaceCapabilities.None,
    string FilterGroupName = "Documents");
