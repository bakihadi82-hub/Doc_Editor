using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace PdfStudio.Core.Formats.Odf;

internal static class OdtXmlHelpers
{
    public static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    public static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    public static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    public static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    public static readonly XNamespace Fo = "urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0";
    public static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    public static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";
    public static readonly XNamespace SvgNs = "urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0";
    public static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
    public static readonly XNamespace Meta = "urn:oasis:names:tc:opendocument:xmlns:meta:1.0";
    public static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    public static readonly XNamespace Of = "urn:oasis:names:tc:opendocument:xmlns:of:1.2";

    public static double? ParseLengthPt(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim().ToLowerInvariant();
        double factor = 1.0;
        string numStr = s;
        if (s.EndsWith("in")) { factor = 72.0; numStr = s[..^2]; }
        else if (s.EndsWith("cm")) { factor = 72.0 / 2.54; numStr = s[..^2]; }
        else if (s.EndsWith("mm")) { factor = 72.0 / 25.4; numStr = s[..^2]; }
        else if (s.EndsWith("pt")) { factor = 1.0; numStr = s[..^2]; }
        else if (s.EndsWith("pc")) { factor = 12.0; numStr = s[..^2]; }
        else if (s.EndsWith("px")) { factor = 0.75; numStr = s[..^2]; }
        else return null;

        return double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
            ? v * factor
            : null;
    }

    public static string FormatPt(double pt) =>
        $"{pt.ToString("0.##", CultureInfo.InvariantCulture)}pt";

    public static string FormatIn(double pt) =>
        $"{(pt / 72.0).ToString("0.####", CultureInfo.InvariantCulture)}in";

    public static string? NormalizeHex(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim();
        if (string.Equals(s, "transparent", StringComparison.OrdinalIgnoreCase)) return null;
        if (!s.StartsWith('#')) s = "#" + s;
        return s.Length is 7 or 9 ? s.ToUpperInvariant() : null;
    }

    public static XDocument? ReadXmlEntry(ZipArchive archive, string entryPath)
    {
        var entry = archive.GetEntry(entryPath);
        if (entry is null) return null;
        using var stream = entry.Open();
        return XDocument.Load(stream, LoadOptions.PreserveWhitespace);
    }

    public static void WriteTextEntry(ZipArchive archive, string entryPath, string content, CompressionLevel level = CompressionLevel.Optimal)
    {
        var entry = archive.CreateEntry(entryPath, level);
        using var stream = entry.Open();
        byte[] bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    public static void WriteXmlEntry(ZipArchive archive, string entryPath, XDocument doc)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var stream = entry.Open();
        doc.Save(stream, SaveOptions.DisableFormatting);
    }

    public static void WriteBinaryEntry(ZipArchive archive, string entryPath, byte[] bytes)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var stream = entry.Open();
        stream.Write(bytes, 0, bytes.Length);
    }

    public static void WriteOdfArchiveAtomic(string targetFilePath, string mimeType, Action<ZipArchive, List<(string Path, string MediaType)>> populate)
    {
        string dir = Path.GetDirectoryName(targetFilePath) ?? ".";
        Directory.CreateDirectory(dir);
        string tempPath = Path.Combine(dir, $".{Path.GetFileName(targetFilePath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                // ODF 1.2/1.3 requires 'mimetype' to be the FIRST entry, stored uncompressed.
                var mimeEntry = archive.CreateEntry("mimetype", CompressionLevel.NoCompression);
                using (var ms = mimeEntry.Open())
                {
                    byte[] mimeBytes = Encoding.ASCII.GetBytes(mimeType);
                    ms.Write(mimeBytes, 0, mimeBytes.Length);
                }

                var manifestFiles = new List<(string Path, string MediaType)>
                {
                    ("/", mimeType)
                };
                populate(archive, manifestFiles);

                var manifestDoc = new XDocument(
                    new XDeclaration("1.0", "UTF-8", null),
                    new XElement(Manifest + "manifest",
                        new XAttribute(XNamespace.Xmlns + "manifest", Manifest),
                        new XAttribute(Manifest + "version", "1.2"),
                        manifestFiles.Select(f =>
                            new XElement(Manifest + "file-entry",
                                new XAttribute(Manifest + "full-path", f.Path),
                                new XAttribute(Manifest + "media-type", f.MediaType)))));
                WriteXmlEntry(archive, "META-INF/manifest.xml", manifestDoc);
            }

            var info = new FileInfo(tempPath);
            if (!info.Exists || info.Length == 0)
                throw new IOException("Atomic OpenDocument save verification failed.");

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

    public static XDocument BuildMetaXml(string title) => new(
        new XDeclaration("1.0", "UTF-8", null),
        new XElement(Office + "document-meta",
            new XAttribute(XNamespace.Xmlns + "office", Office),
            new XAttribute(XNamespace.Xmlns + "meta", Meta),
            new XAttribute(XNamespace.Xmlns + "dc", Dc),
            new XAttribute(Office + "version", "1.2"),
            new XElement(Office + "meta",
                new XElement(Meta + "generator", "Document Studio"),
                new XElement(Dc + "title", title),
                new XElement(Meta + "creation-date", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)))));

    public static string MimeTypeToExtension(string mime) => mime.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        "image/bmp" => ".bmp",
        "image/svg+xml" => ".svg",
        _ => ".png"
    };

    public static string ExtensionToMimeType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".svg" => "image/svg+xml",
        _ => "image/png"
    };
}
