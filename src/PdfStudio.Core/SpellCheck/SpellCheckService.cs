using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using PdfStudio.Core.Documents.Flow;
using WeCantSpell.Hunspell;

namespace PdfStudio.Core.SpellCheck;

public sealed record SpellCheckBlockInput(int BlockIndex, string Text, int TableRow = -1, int TableCol = -1);

/// <summary>
/// Offline Hunspell spellcheck service backed by embedded SCOWL dictionaries,
/// regional overlays, session ignores, and an atomic user dictionary file.
/// </summary>
public sealed partial class SpellCheckService
{
    private const int MaxCachedTexts = 2048;

    private readonly object _lock = new();
    private readonly string _userDictionaryPath;
    private readonly HashSet<string> _ignoredWords = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _userWords = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WordList> _loadedWordLists = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> _regionalOverlays = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int Start, int Length, string Word)[]> _textScanCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _textScanCacheOrder = new();
    private int _cacheGeneration;
    private string _language = "en-US";
    private bool _userDictionaryLoaded;

    public SpellCheckService(string? userDictionaryPath = null)
    {
        _userDictionaryPath = string.IsNullOrWhiteSpace(userDictionaryPath)
            ? GetDefaultUserDictionaryPath()
            : userDictionaryPath;
    }

    public string Language
    {
        get
        {
            lock (_lock) return _language;
        }
        set
        {
            string normalized = NormalizeLanguage(value);
            lock (_lock)
            {
                if (!string.Equals(_language, normalized, StringComparison.Ordinal))
                {
                    _language = normalized;
                    ClearTextScanCacheLocked();
                }
            }
        }
    }

    public static string GetDefaultUserDictionaryPath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "PdfStudio", "user_dictionary.txt");
    }

    public bool CheckWord(string? word)
    {
        if (string.IsNullOrWhiteSpace(word)) return true;
        string cleaned = TrimSurroundingPunctuation(word);
        if (cleaned.Length <= 1) return true;
        if (ShouldSkipToken(cleaned)) return true;

        lock (_lock)
        {
            EnsureUserDictionaryLoadedLocked();
            if (_ignoredWords.Contains(cleaned) || _userWords.Contains(cleaned)) return true;

            string lang = _language;
            var overlay = GetOrLoadRegionalOverlayLocked(lang);
            if (overlay.Contains(cleaned)) return true;

            var list = GetOrLoadWordListLocked(lang);
            if (list.Check(cleaned)) return true;

            // Handle possessive suffix (e.g., "company's")
            if (cleaned.EndsWith("'s", StringComparison.OrdinalIgnoreCase) ||
                cleaned.EndsWith("’s", StringComparison.OrdinalIgnoreCase))
            {
                string stem = cleaned[..^2];
                if (stem.Length > 0 && (_userWords.Contains(stem) || overlay.Contains(stem) || list.Check(stem)))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public IReadOnlyList<string> Suggest(string? word, int maxSuggestions = 5)
    {
        if (string.IsNullOrWhiteSpace(word) || maxSuggestions <= 0) return [];
        string cleaned = TrimSurroundingPunctuation(word);
        if (cleaned.Length == 0) return [];

        lock (_lock)
        {
            var list = GetOrLoadWordListLocked(_language);
            var results = new List<string>(maxSuggestions);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string suggestion in list.Suggest(cleaned))
            {
                if (seen.Add(suggestion))
                {
                    results.Add(suggestion);
                    if (results.Count >= maxSuggestions) break;
                }
            }
            return results;
        }
    }

    public void IgnoreAll(string? word)
    {
        string cleaned = TrimSurroundingPunctuation(word ?? string.Empty);
        if (cleaned.Length == 0) return;
        lock (_lock)
        {
            if (_ignoredWords.Add(cleaned))
            {
                ClearTextScanCacheLocked();
            }
        }
    }

    public void AddToDictionary(string? word)
    {
        string cleaned = TrimSurroundingPunctuation(word ?? string.Empty);
        if (cleaned.Length == 0) return;

        List<string> snapshot;
        lock (_lock)
        {
            EnsureUserDictionaryLoadedLocked();
            if (!_userWords.Add(cleaned)) return;
            ClearTextScanCacheLocked();
            snapshot = _userWords.OrderBy(w => w, StringComparer.OrdinalIgnoreCase).ToList();
        }

        SaveUserDictionaryAtomic(snapshot);
    }

    public void ClearIgnored()
    {
        lock (_lock)
        {
            if (_ignoredWords.Count > 0)
            {
                _ignoredWords.Clear();
                ClearTextScanCacheLocked();
            }
        }
    }

    public Task<IReadOnlyList<SpellCheckError>> CheckDocumentAsync(FlowDocument document, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<SpellCheckError>>(() =>
        {
            var errors = new List<SpellCheckError>();
            for (int bIdx = 0; bIdx < document.Blocks.Count; bIdx++)
            {
                ct.ThrowIfCancellationRequested();
                switch (document.Blocks[bIdx])
                {
                    case FlowParagraphBlock para:
                        ScanText(para.PlainText, bIdx, -1, -1, errors, ct);
                        break;
                    case FlowTableBlock table:
                        for (int r = 0; r < table.Rows.Count; r++)
                        {
                            var row = table.Rows[r];
                            for (int c = 0; c < row.Cells.Count; c++)
                            {
                                ScanText(row.Cells[c].Text, bIdx, r, c, errors, ct);
                            }
                        }
                        break;
                }
            }
            return errors;
        }, ct);
    }

    public Task<IReadOnlyList<SpellCheckError>> CheckSnapshotAsync(IReadOnlyList<SpellCheckBlockInput> blocks, CancellationToken ct = default)
    {
        return Task.Run<IReadOnlyList<SpellCheckError>>(() =>
        {
            var errors = new List<SpellCheckError>();
            for (int i = 0; i < blocks.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var block = blocks[i];
                ScanText(block.Text, block.BlockIndex, block.TableRow, block.TableCol, errors, ct);
            }
            return errors;
        }, ct);
    }

    private void ClearTextScanCacheLocked()
    {
        _cacheGeneration++;
        _textScanCache.Clear();
        _textScanCacheOrder.Clear();
    }

    private void ScanText(string text, int blockIndex, int tableRow, int tableCol, List<SpellCheckError> errors, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        int gen;
        (int Start, int Length, string Word)[]? cached;
        lock (_lock)
        {
            gen = _cacheGeneration;
            _textScanCache.TryGetValue(text, out cached);
        }

        if (cached is not null)
        {
            for (int i = 0; i < cached.Length; i++)
            {
                var item = cached[i];
                errors.Add(new SpellCheckError(blockIndex, item.Start, item.Length, item.Word, tableRow, tableCol));
            }
            return;
        }

        // Track URLs/emails so we skip tokens inside them.
        var skippedRanges = new List<(int Start, int End)>();
        foreach (Match m in UrlOrEmailRegex().Matches(text))
        {
            skippedRanges.Add((m.Index, m.Index + m.Length));
        }

        var found = new List<(int Start, int Length, string Word)>();
        foreach (Match match in WordTokenRegex().Matches(text))
        {
            ct.ThrowIfCancellationRequested();
            int start = match.Index;
            int end = start + match.Length;
            if (IsInsideAnyRange(start, end, skippedRanges)) continue;

            string token = match.Value.Replace('’', '\'');
            if (!CheckWord(token))
            {
                found.Add((start, match.Length, match.Value));
                errors.Add(new SpellCheckError(blockIndex, start, match.Length, match.Value, tableRow, tableCol));
            }
        }

        var entry = found.Count == 0 ? [] : found.ToArray();
        lock (_lock)
        {
            if (_cacheGeneration == gen && !_textScanCache.ContainsKey(text))
            {
                if (_textScanCache.Count >= MaxCachedTexts && _textScanCacheOrder.Count > 0)
                {
                    string oldest = _textScanCacheOrder.Dequeue();
                    _textScanCache.Remove(oldest);
                }
                _textScanCache[text] = entry;
                _textScanCacheOrder.Enqueue(text);
            }
        }
    }

    private WordList GetOrLoadWordListLocked(string lang)
    {
        if (_loadedWordLists.TryGetValue(lang, out var cached)) return cached;

        WordList? list = TryLoadFromDisk(lang);
        list ??= LoadEmbeddedFallback("en_US");
        _loadedWordLists[lang] = list;
        return list;
    }

    private static WordList? TryLoadFromDisk(string lang)
    {
        string fileStem = lang.Replace('-', '_');
        string dir = Path.Combine(AppContext.BaseDirectory, "Dictionaries");
        string affPath = Path.Combine(dir, fileStem + ".aff");
        string dicPath = Path.Combine(dir, fileStem + ".dic");
        if (!File.Exists(affPath) || !File.Exists(dicPath)) return null;

        using var dicStream = File.OpenRead(dicPath);
        using var affStream = File.OpenRead(affPath);
        return WordList.CreateFromStreams(dicStream, affStream);
    }

    private static WordList LoadEmbeddedFallback(string fileStem)
    {
        var asm = typeof(SpellCheckService).Assembly;
        string affName = FindResourceName(asm, $"{fileStem}.aff");
        string dicName = FindResourceName(asm, $"{fileStem}.dic");

        using var dicStream = asm.GetManifestResourceStream(dicName)
            ?? throw new InvalidOperationException($"Embedded dictionary resource '{dicName}' not found.");
        using var affStream = asm.GetManifestResourceStream(affName)
            ?? throw new InvalidOperationException($"Embedded affix resource '{affName}' not found.");
        return WordList.CreateFromStreams(dicStream, affStream);
    }

    private HashSet<string> GetOrLoadRegionalOverlayLocked(string lang)
    {
        if (_regionalOverlays.TryGetValue(lang, out var cached)) return cached;

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string fileStem = lang.Replace('-', '_');
        string? resSuffix = fileStem is "en_GB" or "en_CA" ? $"{fileStem}.extra.txt" : null;
        if (resSuffix is not null)
        {
            var asm = typeof(SpellCheckService).Assembly;
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(resSuffix, StringComparison.OrdinalIgnoreCase));
            if (resName is not null)
            {
                using var stream = asm.GetManifestResourceStream(resName);
                if (stream is not null)
                {
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    while (reader.ReadLine() is { } line)
                    {
                        string w = line.Trim();
                        if (w.Length > 0 && !w.StartsWith('#')) set.Add(w);
                    }
                }
            }
        }

        _regionalOverlays[lang] = set;
        return set;
    }

    private void EnsureUserDictionaryLoadedLocked()
    {
        if (_userDictionaryLoaded) return;
        _userDictionaryLoaded = true;
        if (!File.Exists(_userDictionaryPath)) return;

        try
        {
            foreach (string line in File.ReadAllLines(_userDictionaryPath, Encoding.UTF8))
            {
                string w = line.Trim();
                if (w.Length > 0) _userWords.Add(w);
            }
        }
        catch
        {
            // Keep running cleanly if the user dictionary cannot be read.
        }
    }

    private void SaveUserDictionaryAtomic(IReadOnlyList<string> words)
    {
        string dir = Path.GetDirectoryName(_userDictionaryPath) ?? ".";
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, $".user_dictionary.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllLines(tmp, words, Encoding.UTF8);
            File.Move(tmp, _userDictionaryPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                try { File.Delete(tmp); } catch { /* ignore */ }
            }
        }
    }

    private static string FindResourceName(Assembly asm, string suffix) =>
        asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException($"Embedded dictionary resource ending with '{suffix}' was not found.");

    private static bool ShouldSkipToken(string token)
    {
        if (token.Contains('@') || token.StartsWith("http", StringComparison.OrdinalIgnoreCase) || token.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            return true;

        bool hasDigit = false;
        bool hasLetter = false;
        int upperCount = 0;
        int letterCount = 0;
        foreach (char c in token)
        {
            if (char.IsDigit(c)) hasDigit = true;
            if (char.IsLetter(c))
            {
                hasLetter = true;
                letterCount++;
                if (char.IsUpper(c)) upperCount++;
            }
        }

        if (!hasLetter || hasDigit) return true;
        if (letterCount >= 2 && upperCount == letterCount) return true; // ALL-CAPS acronym
        return false;
    }

    private static string TrimSurroundingPunctuation(string word) =>
        word.Trim().Trim('\'', '’', '"', '(', ')', '[', ']', '{', '}', '.', ',', ';', ':', '!', '?', '-', '–', '—');

    private static bool IsInsideAnyRange(int start, int end, List<(int Start, int End)> ranges)
    {
        foreach (var (rs, re) in ranges)
        {
            if (start >= rs && end <= re) return true;
        }
        return false;
    }

    private static string NormalizeLanguage(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "en-gb" or "en_gb" => "en-GB",
        "en-ca" or "en_ca" => "en-CA",
        _ => "en-US"
    };

    [GeneratedRegex(@"[A-Za-z]+(?:['’][A-Za-z]+)*", RegexOptions.Compiled)]
    private static partial Regex WordTokenRegex();

    [GeneratedRegex(@"(?:https?://\S+|www\.\S+|\b[\w.\-+]+@[\w\-]+\.[\w.\-]+\b)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex UrlOrEmailRegex();
}
