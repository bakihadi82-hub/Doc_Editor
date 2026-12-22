using System.Text;
using System.Text.RegularExpressions;
using PdfStudio.Core.Documents;

namespace PdfStudio.App.ViewModels;

/// <summary>
/// Shared search and replacement helpers supporting plain text, MatchCase, WholeWord, and safe Regex (250ms timeout).
/// </summary>
internal static class TextReplaceUtility
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    public static bool TryBuildRegex(SearchQuery query, out Regex? regex, out string? error)
    {
        regex = null;
        error = null;

        if (string.IsNullOrEmpty(query.Query))
            return false;

        string pattern = query.UseRegex ? query.Query : Regex.Escape(query.Query);
        if (query.WholeWord)
        {
            pattern = $@"\b(?:{pattern})\b";
        }

        RegexOptions options = RegexOptions.CultureInvariant;
        if (!query.MatchCase)
        {
            options |= RegexOptions.IgnoreCase;
        }

        try
        {
            regex = new Regex(pattern, options, RegexTimeout);
            return true;
        }
        catch (RegexParseException ex)
        {
            error = $"Invalid regex: {ex.Message}";
            return false;
        }
        catch (ArgumentException ex)
        {
            error = $"Invalid pattern: {ex.Message}";
            return false;
        }
    }

    public static IReadOnlyList<(int Offset, int Length)> FindAllMatches(
        string? input,
        SearchQuery query,
        out string? error)
    {
        error = null;
        string text = input ?? string.Empty;
        if (string.IsNullOrEmpty(query.Query) || string.IsNullOrEmpty(text))
            return [];

        if (!query.UseRegex && !query.WholeWord)
        {
            StringComparison cmp = query.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var list = new List<(int, int)>();
            int idx = 0;
            int step = Math.Max(1, query.Query.Length);
            while ((idx = text.IndexOf(query.Query, idx, cmp)) >= 0)
            {
                list.Add((idx, query.Query.Length));
                idx += step;
            }
            return list;
        }

        if (!TryBuildRegex(query, out Regex? regex, out error) || regex is null)
            return [];

        try
        {
            var list = new List<(int, int)>();
            foreach (Match m in regex.Matches(text))
            {
                if (m.Success && m.Length > 0)
                {
                    list.Add((m.Index, m.Length));
                }
            }
            return list;
        }
        catch (RegexMatchTimeoutException)
        {
            error = "Search timed out (pattern too complex).";
            return [];
        }
    }

    public static bool IsWholeWordMatch(string text, int startIndex, int length)
    {
        if (startIndex < 0 || length <= 0 || startIndex + length > text.Length)
            return false;

        bool leftOk = startIndex == 0 || !IsWordChar(text[startIndex - 1]);
        int endIndex = startIndex + length;
        bool rightOk = endIndex >= text.Length || !IsWordChar(text[endIndex]);
        return leftOk && rightOk;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    public static bool TryReplaceFirst(
        string? input,
        string query,
        string? replacement,
        out string updated)
        => TryReplaceFirst(input, new SearchQuery(query), replacement, out updated, out _);

    public static bool TryReplaceFirst(
        string? input,
        SearchQuery query,
        string? replacement,
        out string updated,
        out string? error)
    {
        error = null;
        string text = input ?? string.Empty;
        string rep = replacement ?? string.Empty;
        if (string.IsNullOrEmpty(query.Query))
        {
            updated = text;
            return false;
        }

        if (!query.UseRegex && !query.WholeWord)
        {
            StringComparison cmp = query.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int idx = text.IndexOf(query.Query, cmp);
            if (idx < 0)
            {
                updated = text;
                return false;
            }
            updated = string.Concat(text.AsSpan(0, idx), rep, text.AsSpan(idx + query.Query.Length));
            return true;
        }

        if (!TryBuildRegex(query, out Regex? regex, out error) || regex is null)
        {
            updated = text;
            return false;
        }

        try
        {
            Match m = regex.Match(text);
            if (!m.Success)
            {
                updated = text;
                return false;
            }
            string evaluated = query.UseRegex ? m.Result(rep) : rep;
            updated = string.Concat(text.AsSpan(0, m.Index), evaluated, text.AsSpan(m.Index + m.Length));
            return true;
        }
        catch (RegexMatchTimeoutException)
        {
            error = "Replace timed out (pattern too complex).";
            updated = text;
            return false;
        }
        catch (ArgumentException ex)
        {
            error = $"Invalid replacement: {ex.Message}";
            updated = text;
            return false;
        }
    }

    public static string ReplaceAll(
        string? input,
        string query,
        string? replacement,
        out int replacementCount)
        => ReplaceAll(input, new SearchQuery(query), replacement, out replacementCount, out _);

    public static string ReplaceAll(
        string? input,
        SearchQuery query,
        string? replacement,
        out int replacementCount,
        out string? error)
    {
        error = null;
        string text = input ?? string.Empty;
        string rep = replacement ?? string.Empty;
        replacementCount = 0;
        if (string.IsNullOrEmpty(query.Query))
            return text;

        if (!query.UseRegex && !query.WholeWord)
        {
            StringComparison cmp = query.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int pos = 0;
            int hit = text.IndexOf(query.Query, pos, cmp);
            if (hit < 0) return text;

            var sb = new StringBuilder(text.Length);
            while (hit >= 0)
            {
                sb.Append(text, pos, hit - pos);
                sb.Append(rep);
                replacementCount++;
                pos = hit + query.Query.Length;
                hit = text.IndexOf(query.Query, pos, cmp);
            }
            sb.Append(text, pos, text.Length - pos);
            return sb.ToString();
        }

        if (!TryBuildRegex(query, out Regex? regex, out error) || regex is null)
            return text;

        try
        {
            int count = 0;
            string result = regex.Replace(text, m =>
            {
                count++;
                return query.UseRegex ? m.Result(rep) : rep;
            });
            replacementCount = count;
            return result;
        }
        catch (RegexMatchTimeoutException)
        {
            error = "Replace timed out (pattern too complex).";
            return text;
        }
        catch (ArgumentException ex)
        {
            error = $"Invalid replacement: {ex.Message}";
            return text;
        }
    }
}
