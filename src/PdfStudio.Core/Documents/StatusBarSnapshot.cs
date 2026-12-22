namespace PdfStudio.Core.Documents;

/// <summary>
/// Immutable snapshot of live document metrics rendered by the docked shell status bar.
/// </summary>
public sealed record StatusBarSnapshot(
    string SummaryText,
    int? CurrentPage = null,
    int? TotalPages = null,
    int? WordCount = null,
    int? LineCount = null,
    string? FormatLabel = null,
    string? EncodingLabel = null,
    double? ZoomPercent = null,
    string? SelectionOrPositionLabel = null)
{
    public static StatusBarSnapshot Empty { get; } = new("Ready");

    public string PageIndicatorText =>
        CurrentPage is int current && TotalPages is int total && total > 0
            ? $"Page {current} of {total}"
            : string.Empty;

    public string WordCountText =>
        WordCount is int count
            ? count == 1 ? "1 word" : $"{count:N0} words"
            : string.Empty;

    public string ZoomLabel =>
        ZoomPercent is double zoom
            ? $"{Math.Round(zoom):0}%"
            : string.Empty;
}
