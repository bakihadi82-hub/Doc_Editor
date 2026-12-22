using System.Diagnostics;
using System.Text;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.Core.Formats;

/// <summary>
/// Safely detects legacy binary OLE2 (.doc/.xls) files, extracts clean readable text previews
/// without dumping binary garbage, and offers optional conversion when LibreOffice is installed.
/// </summary>
public static class LegacyOle2Detector
{
    private static readonly byte[] Ole2Magic = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    public static bool HasOle2Header(string filePath)
    {
        if (!File.Exists(filePath)) return false;
        Span<byte> buf = stackalloc byte[8];
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return fs.Read(buf) == 8 && buf.SequenceEqual(Ole2Magic);
    }

    public static string? FindLibreOfficeExecutable()
    {
        string[] candidates =
        [
            "soffice",
            "soffice.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program", "soffice.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LibreOffice", "program", "soffice.exe"),
            "/usr/bin/soffice",
            "/usr/local/bin/soffice"
        ];

        foreach (string path in candidates)
        {
            if (Path.IsPathRooted(path))
            {
                if (File.Exists(path)) return path;
            }
            else if (ExistsOnPath(path))
            {
                return path;
            }
        }
        return null;
    }

    public static async Task<string> ConvertWithLibreOfficeAsync(string sourcePath, string targetExtension, CancellationToken ct = default)
    {
        string? soffice = FindLibreOfficeExecutable()
            ?? throw new FileNotFoundException("LibreOffice (soffice) was not found on this system.");

        string ext = targetExtension.Trim().TrimStart('.').ToLowerInvariant();
        string outDir = Path.Combine(Path.GetTempPath(), "PdfStudioLegacy", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outDir);

        var psi = new ProcessStartInfo(soffice)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("--headless");
        psi.ArgumentList.Add("--convert-to");
        psi.ArgumentList.Add(ext);
        psi.ArgumentList.Add("--outdir");
        psi.ArgumentList.Add(outDir);
        psi.ArgumentList.Add(sourcePath);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start LibreOffice converter.");
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));
        await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

        string expected = Path.Combine(outDir, Path.GetFileNameWithoutExtension(sourcePath) + "." + ext);
        if (!File.Exists(expected))
            throw new IOException($"LibreOffice conversion did not produce {Path.GetFileName(expected)}.");
        return expected;
    }

    public static FlowDocument LoadLegacyDocPreview(string filePath)
    {
        bool isOle2 = HasOle2Header(filePath);
        byte[] bytes = File.ReadAllBytes(filePath);
        var lines = ExtractReadableRuns(bytes, minRunLength: 6);

        var doc = new FlowDocument
        {
            HasUnsupportedElements = true,
            UnsupportedElementsWarning = isOle2
                ? "Legacy binary Word (.doc) file opened in read-only preview mode. Save as .docx for full formatting and editing."
                : "This .doc file does not use the standard OLE2 header; showing extracted plain-text preview in read-only mode."
        };

        if (lines.Count == 0)
        {
            doc.Blocks.Add(new FlowParagraphBlock
            {
                Runs = [new FlowRun { Text = "No readable text preview could be extracted from this legacy binary document." }]
            });
        }
        else
        {
            foreach (string line in lines.Take(500))
                doc.Blocks.Add(new FlowParagraphBlock { Runs = [new FlowRun { Text = line }] });
        }

        doc.BaselinePageSettings = doc.PageSettings.Clone();
        return doc;
    }

    public static SpreadsheetWorkbookData LoadLegacyXlsPreview(string filePath)
    {
        bool isOle2 = HasOle2Header(filePath);
        byte[] bytes = File.ReadAllBytes(filePath);
        var strings = ExtractReadableRuns(bytes, minRunLength: 3);

        var workbook = new SpreadsheetWorkbookData
        {
            LegacyBannerMessage = isOle2
                ? "Legacy binary Excel (.xls) workbook opened in read-only preview mode. Save or convert to .xlsx for full formulas and editing."
                : "This .xls file does not use the standard OLE2 header; showing extracted readable preview."
        };

        var sheet = new SpreadsheetSheetData { Name = "Preview" };
        sheet.Rows.Add(["Extracted Value"]);
        sheet.CellMetadata.Add([new SpreadsheetCellMetadata { IsBold = true, LoadedDisplayValue = "Extracted Value" }]);

        foreach (string s in strings.Take(500))
        {
            sheet.Rows.Add([s]);
            sheet.CellMetadata.Add([null]);
        }

        if (sheet.Rows.Count == 1)
        {
            sheet.Rows.Add(["(No readable text cells extracted from legacy binary workbook)"]);
            sheet.CellMetadata.Add([null]);
        }

        workbook.Sheets.Add(sheet);
        return workbook;
    }

    private static List<string> ExtractReadableRuns(byte[] bytes, int minRunLength)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int maxScan = Math.Min(bytes.Length, 2 * 1024 * 1024);

        // Extract printable UTF-16LE runs first (typical in Word/Excel binary streams).
        var sb = new StringBuilder();
        for (int i = 0; i + 1 < maxScan; i += 2)
        {
            char ch = (char)(bytes[i] | (bytes[i + 1] << 8));
            if (IsReadableChar(ch)) sb.Append(ch);
            else FlushRun(sb, results, seen, minRunLength);
        }
        FlushRun(sb, results, seen, minRunLength);

        // Also pull clean ASCII runs if UTF-16LE found very little.
        if (results.Count < 4)
        {
            for (int i = 0; i < maxScan; i++)
            {
                byte b = bytes[i];
                if (b is >= 32 and <= 126 || b == '\t') sb.Append((char)b);
                else FlushRun(sb, results, seen, minRunLength);
            }
            FlushRun(sb, results, seen, minRunLength);
        }

        return results;
    }

    private static void FlushRun(StringBuilder sb, List<string> results, HashSet<string> seen, int minLen)
    {
        if (sb.Length >= minLen)
        {
            string s = sb.ToString().Trim();
            if (s.Length >= minLen &&
                s.Any(char.IsLetter) &&
                !IsOleNoise(s) &&
                seen.Add(s))
            {
                results.Add(s);
            }
        }
        sb.Clear();
    }

    private static bool IsReadableChar(char c) =>
        c is >= ' ' and <= '~' || c is '\t' || (c >= 0x00A0 && c <= 0x024F);

    private static bool IsOleNoise(string s) =>
        s.Contains("Root Entry", StringComparison.OrdinalIgnoreCase) ||
        s.Contains("WordDocument", StringComparison.OrdinalIgnoreCase) ||
        s.Contains("SummaryInformation", StringComparison.OrdinalIgnoreCase) ||
        s.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) && s.Length < 40 && s.Contains("Office", StringComparison.OrdinalIgnoreCase) ||
        s.All(c => c is 'A' or '0' or 'F' or ' ' or '\t');

    private static bool ExistsOnPath(string fileName)
    {
        string? env = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(env)) return false;
        foreach (string dir in env.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(dir, fileName))) return true;
            }
            catch { /* ignore invalid PATH segments */ }
        }
        return false;
    }
}
