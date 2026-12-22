using System.Globalization;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using PdfSharpCore.Pdf.Content;
using PdfSharpCore.Pdf.Content.Objects;
using PdfSharpCore.Pdf.IO;
using PdfSharpCore.Pdf.Security;
using PdfStudio.Core.Annotations;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Forms;

namespace PdfStudio.Editing.PdfSharp;


public sealed partial class PdfSharpEditorService : IPdfEditorService
{
    public Task MergeAsync(IReadOnlyList<string> inputPaths, string outputFilePath, string? password = null, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            string tempPath = Path.Combine(
                Path.GetDirectoryName(outputFilePath)!,
                $".{Path.GetFileName(outputFilePath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                using (var output = new PdfDocument())
                {
                    foreach (string path in inputPaths)
                    {
                        ct.ThrowIfCancellationRequested();
                        using var input = OpenPdf(path, password, PdfDocumentOpenMode.Import);
                        for (int i = 0; i < input.PageCount; i++)
                        {
                            output.AddPage(input.Pages[i]);
                        }
                    }
                    output.Save(tempPath);
                }

                var info = new FileInfo(tempPath);
                if (!info.Exists || info.Length == 0)
                {
                    throw new IOException("Atomic merge verification failed.");
                }

                File.Move(tempPath, outputFilePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
                }
            }
        }, ct);
    }

    public Task ExtractPagesAsync(string sourceFilePath, IReadOnlyList<int> zeroBasedPageIndices, string outputFilePath, string? password = null, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            string tempPath = Path.Combine(
                Path.GetDirectoryName(outputFilePath)!,
                $".{Path.GetFileName(outputFilePath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                using (var input = OpenPdf(sourceFilePath, password, PdfDocumentOpenMode.Import))
                using (var output = new PdfDocument())
                {
                    foreach (int idx in zeroBasedPageIndices)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.AddPage(input.Pages[idx]);
                    }
                    output.Save(tempPath);
                }

                var info = new FileInfo(tempPath);
                if (!info.Exists || info.Length == 0)
                {
                    throw new IOException("Atomic extract verification failed.");
                }

                File.Move(tempPath, outputFilePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
                }
            }
        }, ct);
    }

    public Task SplitEveryNPagesAsync(string sourceFilePath, int pagesPerFile, string outputDirectory, string filePrefix, string? password = null, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pagesPerFile);
        return Task.Run(() =>
        {
            Directory.CreateDirectory(outputDirectory);
            using var input = OpenPdf(sourceFilePath, password, PdfDocumentOpenMode.Import);
            int part = 1;
            for (int start = 0; start < input.PageCount; start += pagesPerFile)
            {
                ct.ThrowIfCancellationRequested();
                using var chunk = new PdfDocument();
                int end = Math.Min(start + pagesPerFile, input.PageCount);
                for (int i = start; i < end; i++)
                {
                    chunk.AddPage(input.Pages[i]);
                }
                chunk.Save(Path.Combine(outputDirectory, $"{filePrefix}_part{part:D3}.pdf"));
                part++;
            }
        }, ct);
    }

}
