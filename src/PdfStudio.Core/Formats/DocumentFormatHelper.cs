namespace PdfStudio.Core.Formats;

public enum DocumentFormatKind
{
    Pdf,
    Spreadsheet,
    RichDocument,
    MarkdownText,
    Image,
    Presentation
}

public sealed record FormatDescriptor(
    DocumentFormatKind Kind,
    string BadgeText,
    string ColorHex,
    string DisplayName,
    string Extension);

public static class DocumentFormatHelper
{
    public static string[] SupportedExtensions => DocumentFormatRegistry.Default.SupportedExtensions.ToArray();

    public static bool IsSupportedFile(string? path)
        => DocumentFormatRegistry.Default.IsSupportedFile(path);

    public static DocumentFormatKind GetFormatKind(string path)
        => DocumentFormatRegistry.Default.Describe(path).Kind;

    public static FormatDescriptor Describe(string path)
    {
        var descriptor = DocumentFormatRegistry.Default.Describe(path);
        return new FormatDescriptor(
            descriptor.Kind,
            descriptor.BadgeText,
            descriptor.ColorHex,
            descriptor.DisplayName,
            descriptor.Extension);
    }

    public static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):0.##} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.##} GB";
    }
}
