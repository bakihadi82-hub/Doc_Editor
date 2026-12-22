using Avalonia.Platform.Storage;
using PdfStudio.App.ViewModels;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.Services;

/// <summary>
/// Registers built-in document workspace factories with <see cref="IDocumentFormatRegistry"/>
/// and constructs file picker filters dynamically from registered descriptors.
/// </summary>
public static class DocumentFormatRegistration
{
    public static IDocumentFormatRegistry CreateDefaultRegistry()
    {
        var registry = new DocumentFormatRegistry(registerBuiltInFormats: true);
        registry.RegisterWorkspaceFactory(DocumentFormatKind.Pdf, path => new PdfWorkspaceViewModel(path));
        registry.RegisterWorkspaceFactory(DocumentFormatKind.Spreadsheet, path => new SpreadsheetWorkspaceViewModel(path));
        registry.RegisterWorkspaceFactory(DocumentFormatKind.RichDocument, path => new RichDocWorkspaceViewModel(path));
        registry.RegisterWorkspaceFactory(DocumentFormatKind.MarkdownText, path => new MarkdownTextWorkspaceViewModel(path));
        registry.RegisterWorkspaceFactory(DocumentFormatKind.Image, path => new ImageWorkspaceViewModel(path));
        registry.RegisterWorkspaceFactory(DocumentFormatKind.Presentation, path => new PresentationWorkspaceViewModel(path));
        return registry;
    }

    public static IReadOnlyList<FilePickerFileType> BuildOpenFilePickerFilters(IDocumentFormatRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        var formats = registry.RegisteredFormats;
        var allPatterns = formats.Select(f => $"*{f.Extension}").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var filters = new List<FilePickerFileType>
        {
            new("All Supported Documents") { Patterns = allPatterns }
        };

        foreach (var group in formats.GroupBy(f => f.FilterGroupName, StringComparer.OrdinalIgnoreCase))
        {
            filters.Add(new FilePickerFileType(group.Key)
            {
                Patterns = group.Select(f => $"*{f.Extension}").Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            });
        }

        return filters;
    }
}
