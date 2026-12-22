using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats.Html;

namespace PdfStudio.Core.Formats.Epub;

/// <summary>
/// Native EPUB 2/3 e-book reader parsing container.xml, OPF manifest/spine, NCX/NAV TOC,
/// and XHTML chapters directly into a reflowable <see cref="FlowDocument"/> with chapter heading anchors.
/// </summary>
public static class EpubDocumentService
{
    public static Task<FlowDocument> LoadAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var archive = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

            var containerXml = LoadXml(archive, "META-INF/container.xml")
                ?? throw new InvalidDataException("EPUB archive is missing META-INF/container.xml.");

            XNamespace cNs = "urn:oasis:names:tc:opendocument:xmlns:container";
            string? opfPath = containerXml.Descendants(cNs + "rootfile")
                .Select(e => (string?)e.Attribute("full-path"))
                .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));

            if (string.IsNullOrWhiteSpace(opfPath))
                throw new InvalidDataException("EPUB container.xml does not specify an OPF package path.");

            var opfXml = LoadXml(archive, opfPath)
                ?? throw new InvalidDataException($"EPUB archive is missing OPF file '{opfPath}'.");

            string opfDir = GetArchiveDir(opfPath);
            var manifest = new Dictionary<string, (string Href, string MediaType, string? Props)>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in opfXml.Descendants().Where(e => e.Name.LocalName == "item"))
            {
                string? id = (string?)item.Attribute("id");
                string? href = (string?)item.Attribute("href");
                string? media = (string?)item.Attribute("media-type");
                string? props = (string?)item.Attribute("properties");
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(href))
                    manifest[id] = (ResolveArchivePath(opfDir, Uri.UnescapeDataString(href)), media ?? string.Empty, props);
            }

            var tocTitles = ReadTocTitles(archive, manifest);
            var doc = new FlowDocument();

            var bookTitle = opfXml.Descendants().FirstOrDefault(e => e.Name.LocalName == "title")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(bookTitle))
                doc.Blocks.Add(new FlowParagraphBlock { StyleId = FlowStyleIds.Title, Runs = [new FlowRun { Text = bookTitle }] });

            var spineIds = opfXml.Descendants()
                .Where(e => e.Name.LocalName == "itemref")
                .Select(e => (string?)e.Attribute("idref"))
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToList();

            bool firstChapter = true;
            foreach (string idRef in spineIds!)
            {
                ct.ThrowIfCancellationRequested();
                if (!manifest.TryGetValue(idRef, out var entry)) continue;
                var zipEntry = archive.GetEntry(entry.Href);
                if (zipEntry is null) continue;

                string chapterDir = GetArchiveDir(entry.Href);
                string html;
                using (var sr = new StreamReader(zipEntry.Open(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                    html = sr.ReadToEnd();

                if (!firstChapter)
                    doc.Blocks.Add(new FlowPageBreakBlock());
                firstChapter = false;

                var converted = HtmlToFlowConverter.Convert(html, src =>
                {
                    string imgPath = ResolveArchivePath(chapterDir, Uri.UnescapeDataString(src.Split('#')[0]));
                    var ie = archive.GetEntry(imgPath);
                    if (ie is null) return null;
                    using var ms = new MemoryStream();
                    using var es = ie.Open();
                    es.CopyTo(ms);
                    return ms.ToArray();
                });

                bool hasHeading = converted.Blocks.OfType<FlowParagraphBlock>().Any(p => FlowStyleIds.IsHeading(p.StyleId));
                if (!hasHeading && tocTitles.TryGetValue(entry.Href, out string? tocTitle) && !string.IsNullOrWhiteSpace(tocTitle))
                {
                    doc.Blocks.Add(new FlowParagraphBlock
                    {
                        StyleId = FlowStyleIds.Heading1,
                        Runs = [new FlowRun { Text = tocTitle }]
                    });
                }

                doc.Blocks.AddRange(converted.Blocks);
            }

            if (doc.Blocks.Count == 0)
                doc.Blocks.Add(new FlowParagraphBlock { Runs = [new FlowRun { Text = "(Empty EPUB document)" }] });

            doc.BaselinePageSettings = doc.PageSettings.Clone();
            return doc;
        }, ct);
    }

    private static Dictionary<string, string> ReadTocTitles(
        ZipArchive archive,
        Dictionary<string, (string Href, string MediaType, string? Props)> manifest)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Try EPUB 3 nav document first.
        var navItem = manifest.Values.FirstOrDefault(v => v.Props?.Contains("nav", StringComparison.OrdinalIgnoreCase) == true);
        if (!string.IsNullOrEmpty(navItem.Href))
        {
            var navXml = LoadXml(archive, navItem.Href);
            string navDir = GetArchiveDir(navItem.Href);
            if (navXml is not null)
            {
                foreach (var a in navXml.Descendants().Where(e => e.Name.LocalName == "a"))
                {
                    string? href = ((string?)a.Attribute("href"))?.Split('#')[0];
                    string label = a.Value.Trim();
                    if (!string.IsNullOrWhiteSpace(href) && !string.IsNullOrWhiteSpace(label))
                        map.TryAdd(ResolveArchivePath(navDir, Uri.UnescapeDataString(href)), label);
                }
            }
        }

        // Fall back to EPUB 2 NCX.
        var ncxItem = manifest.Values.FirstOrDefault(v => v.MediaType.Contains("ncx", StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(ncxItem.Href))
        {
            var ncxXml = LoadXml(archive, ncxItem.Href);
            string ncxDir = GetArchiveDir(ncxItem.Href);
            if (ncxXml is not null)
            {
                foreach (var np in ncxXml.Descendants().Where(e => e.Name.LocalName == "navPoint"))
                {
                    string? label = np.Descendants().FirstOrDefault(e => e.Name.LocalName == "text")?.Value?.Trim();
                    string? src = ((string?)np.Descendants().FirstOrDefault(e => e.Name.LocalName == "content")?.Attribute("src"))?.Split('#')[0];
                    if (!string.IsNullOrWhiteSpace(src) && !string.IsNullOrWhiteSpace(label))
                        map.TryAdd(ResolveArchivePath(ncxDir, Uri.UnescapeDataString(src)), label);
                }
            }
        }

        return map;
    }

    private static XDocument? LoadXml(ZipArchive archive, string entryPath)
    {
        var entry = archive.GetEntry(entryPath);
        if (entry is null) return null;
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static string GetArchiveDir(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..(slash + 1)];
    }

    private static string ResolveArchivePath(string baseDir, string relative)
    {
        string combined = (relative.StartsWith('/') ? relative.TrimStart('/') : baseDir + relative).Replace('\\', '/');
        var stack = new Stack<string>();
        foreach (string part in combined.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..") { if (stack.Count > 0) stack.Pop(); }
            else stack.Push(part);
        }
        return string.Join('/', stack.Reverse());
    }
}
