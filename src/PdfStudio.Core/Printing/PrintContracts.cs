using System.Globalization;
using PdfStudio.Core.Documents;

namespace PdfStudio.Core.Printing;

public enum PrintOrientation
{
    Auto = 0,
    Portrait = 1,
    Landscape = 2
}

public sealed record PrintSettings(
    string PrinterName,
    string PageRangeSpec = "All",
    int CurrentPageOneBased = 1,
    int Copies = 1,
    PrintOrientation Orientation = PrintOrientation.Auto,
    bool FitToPage = true,
    int Dpi = 300);

public sealed record PrintResult(bool Succeeded, int PagesPrinted, string Message);

public interface IPrintService
{
    IReadOnlyList<string> GetInstalledPrinters();
    string GetDefaultPrinterName();
    Task<PrintResult> PrintAsync(
        IPrintableDocument document,
        PrintSettings settings,
        IProgress<(int Current, int Total)>? progress = null,
        CancellationToken ct = default);
}

/// <summary>
/// Parses user-facing page range specs such as "All", "Current", "3", "1-3", "4-", or "1-3, 5, 7-8"
/// into sorted, deduplicated 0-based page indices.
/// </summary>
public static class PageRangeParser
{
    public static bool TryParseZeroBasedPages(
        string? spec,
        int totalPages,
        int currentPageOneBased,
        out IReadOnlyList<int> pages,
        out string? error)
    {
        pages = [];
        error = null;

        if (totalPages <= 0)
        {
            error = "The document has no printable pages.";
            return false;
        }

        string trimmed = (spec ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            trimmed.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            pages = Enumerable.Range(0, totalPages).ToArray();
            return true;
        }

        if (trimmed.Equals("current", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("current page", StringComparison.OrdinalIgnoreCase))
        {
            int cur = Math.Clamp(currentPageOneBased, 1, totalPages);
            pages = [cur - 1];
            return true;
        }

        var result = new SortedSet<int>();
        string[] tokens = trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            error = "Enter a valid page range (e.g., 1-3, 5).";
            return false;
        }

        foreach (string token in tokens)
        {
            int dashIdx = token.IndexOf('-');
            if (dashIdx < 0)
            {
                if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out int single))
                {
                    error = $"Invalid page number \"{token}\".";
                    return false;
                }
                if (single < 1 || single > totalPages)
                {
                    error = $"Page {single} is out of range (1–{totalPages}).";
                    return false;
                }
                result.Add(single - 1);
                continue;
            }

            if (token.IndexOf('-', dashIdx + 1) >= 0)
            {
                error = $"Invalid page range \"{token}\".";
                return false;
            }

            string left = token[..dashIdx].Trim();
            string right = token[(dashIdx + 1)..].Trim();

            if (string.IsNullOrEmpty(left) && string.IsNullOrEmpty(right))
            {
                error = $"Invalid page range \"{token}\".";
                return false;
            }

            int start;
            int end;

            if (string.IsNullOrEmpty(left))
            {
                start = 1;
            }
            else if (!int.TryParse(left, NumberStyles.Integer, CultureInfo.InvariantCulture, out start))
            {
                error = $"Invalid start page in \"{token}\".";
                return false;
            }

            if (string.IsNullOrEmpty(right))
            {
                end = totalPages;
            }
            else if (!int.TryParse(right, NumberStyles.Integer, CultureInfo.InvariantCulture, out end))
            {
                error = $"Invalid end page in \"{token}\".";
                return false;
            }

            if (start < 1 || start > totalPages || end < 1 || end > totalPages)
            {
                error = $"Page range \"{token}\" is out of range (1–{totalPages}).";
                return false;
            }

            if (start > end)
            {
                (start, end) = (end, start);
            }

            for (int p = start; p <= end; p++)
            {
                result.Add(p - 1);
            }
        }

        if (result.Count == 0)
        {
            error = "No pages matched the specified range.";
            return false;
        }

        pages = result.ToArray();
        return true;
    }
}
