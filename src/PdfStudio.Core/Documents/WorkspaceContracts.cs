namespace PdfStudio.Core.Documents;

public enum ExportFormat
{
    Pdf,
    Docx,
    Odt,
    Rtf,
    Xlsx,
    Ods,
    Csv,
    Tsv,
    Markdown,
    Html,
    PlainText,
    Png,
    Jpeg,
    Webp,
    Bmp
}

public sealed record ExportResult(bool Succeeded, string OutputPath, string? Message = null);

public sealed record SearchQuery(string Query, bool MatchCase = false, bool WholeWord = false, bool UseRegex = false);

public sealed record SearchSummary(int TotalMatches, int ActiveMatchIndex)
{
    public static SearchSummary Empty { get; } = new(0, -1);

    public string Label =>
        TotalMatches > 0 && ActiveMatchIndex >= 0
            ? $"{ActiveMatchIndex + 1} of {TotalMatches}"
            : "0 of 0";
}
