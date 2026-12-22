using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Markdig;
using Markdig.Syntax;

namespace PdfStudio.Core.Formats;

public sealed record TextFileLoadResult(
    string Content,
    string EncodingName,
    string LineEnding,
    bool IsTruncatedLargeFile,
    long FileSizeBytes);

public static class MarkdownTextService
{
    public const long MaxEditableBytes = 20L * 1024 * 1024;
    public const int LargeFilePreviewBytes = 512 * 1024;

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    static MarkdownTextService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static async Task<string> LoadAsync(string filePath, CancellationToken ct = default)
        => (await LoadWithMetadataAsync(filePath, ct).ConfigureAwait(false)).Content;

    public static Task<TextFileLoadResult> LoadWithMetadataAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var fi = new FileInfo(filePath);
            long size = fi.Length;
            bool truncated = size > MaxEditableBytes;
            int bytesToRead = truncated ? LargeFilePreviewBytes : (int)Math.Min(size, int.MaxValue);

            byte[] buffer = new byte[bytesToRead];
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536))
            {
                int total = 0;
                while (total < bytesToRead)
                {
                    ct.ThrowIfCancellationRequested();
                    int read = stream.Read(buffer, total, bytesToRead - total);
                    if (read == 0) break;
                    total += read;
                }
                if (total < buffer.Length) Array.Resize(ref buffer, total);
            }

            var (encoding, encName, preambleLen) = SpreadsheetService.DetectTextEncoding(buffer);
            string content = encoding.GetString(buffer, preambleLen, buffer.Length - preambleLen);
            string lineEnding = content.Contains("\r\n", StringComparison.Ordinal) ? "CRLF" : "LF";
            return new TextFileLoadResult(content, encName, lineEnding, truncated, size);
        }, ct);
    }

    public static Task SaveAtomicAsync(string targetFilePath, string content, CancellationToken ct = default)
        => SaveAtomicAsync(targetFilePath, content, "UTF-8", "LF", ct);

    public static async Task SaveAtomicAsync(
        string targetFilePath,
        string content,
        string encodingName,
        string lineEnding,
        CancellationToken ct = default)
    {
        string dir = Path.GetDirectoryName(targetFilePath) ?? ".";
        Directory.CreateDirectory(dir);
        string tempPath = Path.Combine(dir, $".{Path.GetFileName(targetFilePath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            string normalized = (content ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            if (string.Equals(lineEnding, "CRLF", StringComparison.OrdinalIgnoreCase))
                normalized = normalized.Replace("\n", "\r\n");

            Encoding enc = encodingName switch
            {
                "UTF-8 BOM" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
                "UTF-16 LE" or "UTF-16" => new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
                "UTF-16 BE" => new UnicodeEncoding(bigEndian: true, byteOrderMark: true),
                _ => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
            };

            await File.WriteAllTextAsync(tempPath, normalized, enc, ct).ConfigureAwait(false);

            var info = new FileInfo(tempPath);
            if (!info.Exists)
                throw new IOException("Atomic text save verification failed.");

            File.Move(tempPath, targetFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }
        }
    }

    public static bool TryFormatJson(string input, out string formatted, out string? error)
    {
        try
        {
            using var doc = JsonDocument.Parse(input);
            formatted = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            formatted = input;
            error = $"Invalid JSON at line {ex.LineNumber + 1}: {ex.Message}";
            return false;
        }
    }

    public static bool TryFormatXml(string input, out string formatted, out string? error)
    {
        try
        {
            var doc = XDocument.Parse(input, LoadOptions.None);
            formatted = doc.ToString(SaveOptions.None);
            error = null;
            return true;
        }
        catch (System.Xml.XmlException ex)
        {
            formatted = input;
            error = $"Invalid XML at line {ex.LineNumber}: {ex.Message}";
            return false;
        }
    }

    public static MarkdownDocument ParseMarkdown(string markdown)
        => Markdown.Parse(markdown ?? string.Empty, Pipeline);
}
