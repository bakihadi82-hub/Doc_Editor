using System.Runtime.InteropServices;
using PdfStudio.Core.Documents;
using SkiaSharp;

namespace PdfStudio.Core.Printing;

/// <summary>
/// Pure Win32 GDI / winspool printing implementation guarded cleanly for non-Windows hosts.
/// </summary>
public sealed class WindowsPrintService : IPrintService
{
    private const uint PrinterEnumLocal = 0x00000002;
    private const uint PrinterEnumConnections = 0x00000004;
    private const int HorzRes = 8;
    private const int VertRes = 10;
    private const int LogPixelsX = 88;
    private const int LogPixelsY = 90;
    private const uint BiRgb = 0;
    private const uint DibRgbColors = 0;
    private const uint SrcCopy = 0x00CC0020;

    public IReadOnlyList<string> GetInstalledPrinters()
    {
        if (!OperatingSystem.IsWindows())
            return [];

        try
        {
            uint flags = PrinterEnumLocal | PrinterEnumConnections;
            EnumPrintersW(flags, null, 4, IntPtr.Zero, 0, out uint bytesNeeded, out _);
            if (bytesNeeded == 0)
                return [];

            IntPtr buffer = Marshal.AllocHGlobal((int)bytesNeeded);
            try
            {
                if (!EnumPrintersW(flags, null, 4, buffer, bytesNeeded, out _, out uint returned))
                    return [];

                var printers = new List<string>((int)returned);
                int structSize = Marshal.SizeOf<PrinterInfo4W>();
                for (int i = 0; i < returned; i++)
                {
                    IntPtr entryPtr = IntPtr.Add(buffer, i * structSize);
                    var info = Marshal.PtrToStructure<PrinterInfo4W>(entryPtr);
                    if (!string.IsNullOrWhiteSpace(info.pPrinterName))
                        printers.Add(info.pPrinterName);
                }
                return printers.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return [];
        }
    }

    public string GetDefaultPrinterName()
    {
        if (!OperatingSystem.IsWindows())
            return string.Empty;

        try
        {
            int length = 0;
            GetDefaultPrinterW(null, ref length);
            if (length <= 0)
                return string.Empty;

            var sb = new char[length];
            if (!GetDefaultPrinterW(sb, ref length))
                return string.Empty;

            int nullIdx = Array.IndexOf(sb, '\0');
            return nullIdx >= 0 ? new string(sb, 0, nullIdx) : new string(sb);
        }
        catch
        {
            return string.Empty;
        }
    }

    public async Task<PrintResult> PrintAsync(
        IPrintableDocument document,
        PrintSettings settings,
        IProgress<(int Current, int Total)>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(settings);

        if (!PageRangeParser.TryParseZeroBasedPages(
                settings.PageRangeSpec,
                document.PageCount,
                settings.CurrentPageOneBased,
                out var pageIndices,
                out string? rangeError))
        {
            return new PrintResult(false, 0, rangeError ?? "Invalid page range.");
        }

        if (!OperatingSystem.IsWindows())
        {
            return new PrintResult(false, 0, "Physical printing requires Windows.");
        }

        string printerName = string.IsNullOrWhiteSpace(settings.PrinterName)
            ? GetDefaultPrinterName()
            : settings.PrinterName.Trim();

        if (string.IsNullOrWhiteSpace(printerName))
        {
            return new PrintResult(false, 0, "No printer is selected or installed.");
        }

        int copies = Math.Clamp(settings.Copies, 1, 999);
        int dpi = Math.Clamp(settings.Dpi, 72, 600);
        int totalJobs = pageIndices.Count * copies;
        int printed = 0;

        IntPtr hdc = CreateDCW("WINSPOOL", printerName, null, IntPtr.Zero);
        if (hdc == IntPtr.Zero)
        {
            return new PrintResult(false, 0, $"Unable to connect to printer \"{printerName}\".");
        }

        bool docStarted = false;
        try
        {
            var docInfo = new DocInfoW
            {
                cbSize = Marshal.SizeOf<DocInfoW>(),
                lpszDocName = string.IsNullOrWhiteSpace(document.DocumentName) ? "Document" : document.DocumentName
            };

            if (StartDocW(hdc, ref docInfo) <= 0)
            {
                return new PrintResult(false, 0, $"Printer \"{printerName}\" rejected the print job.");
            }
            docStarted = true;

            int printableW = Math.Max(1, GetDeviceCaps(hdc, HorzRes));
            int printableH = Math.Max(1, GetDeviceCaps(hdc, VertRes));
            int logPxX = Math.Max(72, GetDeviceCaps(hdc, LogPixelsX));
            int logPxY = Math.Max(72, GetDeviceCaps(hdc, LogPixelsY));

            for (int copy = 0; copy < copies; copy++)
            {
                foreach (int pageIndex in pageIndices)
                {
                    ct.ThrowIfCancellationRequested();
                    using SKBitmap rawBitmap = await document.RenderPageForPrintAsync(pageIndex, dpi, ct).ConfigureAwait(false);
                    using SKBitmap bgra = EnsureBgraTopDown(rawBitmap, settings.Orientation);

                    if (StartPage(hdc) <= 0)
                    {
                        return new PrintResult(false, printed, $"Printer failed while starting page {pageIndex + 1}.");
                    }

                    bool pageEnded = false;
                    try
                    {
                        (int destX, int destY, int destW, int destH) = ComputeDestinationRect(
                            bgra.Width,
                            bgra.Height,
                            dpi,
                            printableW,
                            printableH,
                            logPxX,
                            logPxY,
                            settings.FitToPage);

                        BlitBitmapToPrinter(hdc, bgra, destX, destY, destW, destH);
                        pageEnded = EndPage(hdc) > 0;
                    }
                    finally
                    {
                        if (!pageEnded)
                        {
                            EndPage(hdc);
                        }
                    }

                    printed++;
                    progress?.Report((printed, totalJobs));
                }
            }

            EndDoc(hdc);
            docStarted = false;
            return new PrintResult(true, printed, $"Sent {printed} {(printed == 1 ? "page" : "pages")} to {printerName}.");
        }
        catch (OperationCanceledException)
        {
            return new PrintResult(false, printed, "Printing was canceled.");
        }
        catch (Exception ex)
        {
            return new PrintResult(false, printed, $"Printing failed: {ex.Message}");
        }
        finally
        {
            if (docStarted)
                EndDoc(hdc);
            DeleteDC(hdc);
        }
    }

    private static SKBitmap EnsureBgraTopDown(SKBitmap source, PrintOrientation orientation)
    {
        bool needsRotate = orientation switch
        {
            PrintOrientation.Portrait => source.Width > source.Height,
            PrintOrientation.Landscape => source.Height > source.Width,
            _ => false
        };

        int targetW = needsRotate ? source.Height : source.Width;
        int targetH = needsRotate ? source.Width : source.Height;

        var info = new SKImageInfo(Math.Max(1, targetW), Math.Max(1, targetH), SKColorType.Bgra8888, SKAlphaType.Premul);
        var result = new SKBitmap(info);
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.White);

        if (needsRotate)
        {
            canvas.Translate(targetW, 0);
            canvas.RotateDegrees(90);
        }

        canvas.DrawBitmap(source, 0, 0);
        canvas.Flush();
        return result;
    }

    private static (int X, int Y, int W, int H) ComputeDestinationRect(
        int srcW,
        int srcH,
        int srcDpi,
        int printableW,
        int printableH,
        int printerDpiX,
        int printerDpiY,
        bool fitToPage)
    {
        if (fitToPage)
        {
            double scale = Math.Min(printableW / Math.Max(1.0, srcW), printableH / Math.Max(1.0, srcH));
            int w = Math.Max(1, (int)Math.Round(srcW * scale));
            int h = Math.Max(1, (int)Math.Round(srcH * scale));
            return ((printableW - w) / 2, (printableH - h) / 2, w, h);
        }

        int actualW = Math.Max(1, (int)Math.Round(srcW * (printerDpiX / (double)srcDpi)));
        int actualH = Math.Max(1, (int)Math.Round(srcH * (printerDpiY / (double)srcDpi)));
        return (Math.Max(0, (printableW - actualW) / 2), Math.Max(0, (printableH - actualH) / 2), actualW, actualH);
    }

    private static void BlitBitmapToPrinter(IntPtr hdc, SKBitmap bgra, int destX, int destY, int destW, int destH)
    {
        var header = new BitmapInfoHeader
        {
            biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
            biWidth = bgra.Width,
            biHeight = -bgra.Height, // negative => top-down DIB matching SKBitmap memory layout
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BiRgb,
            biSizeImage = (uint)(bgra.RowBytes * bgra.Height)
        };

        var bmi = new BitmapInfo { bmiHeader = header };
        IntPtr pixels = bgra.GetPixels();
        if (pixels == IntPtr.Zero)
            return;

        StretchDIBits(
            hdc,
            destX,
            destY,
            destW,
            destH,
            0,
            0,
            bgra.Width,
            bgra.Height,
            pixels,
            ref bmi,
            DibRgbColors,
            SrcCopy);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PrinterInfo4W
    {
        public string? pPrinterName;
        public string? pServerName;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfoW
    {
        public int cbSize;
        public string? lpszDocName;
        public string? lpszOutput;
        public string? lpszDatatype;
        public uint fwType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
        public uint bmiColors;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumPrintersW(
        uint flags,
        string? name,
        uint level,
        IntPtr pPrinterEnum,
        uint cbBuf,
        out uint pcbNeeded,
        out uint pcReturned);

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDefaultPrinterW(char[]? pszBuffer, ref int pcchBuffer);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDCW(string? pwszDriver, string? pwszDevice, string? pszPort, IntPtr pdm);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDocW(IntPtr hdc, ref DocInfoW lpdi);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int EndDoc(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int StartPage(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int EndPage(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int index);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int StretchDIBits(
        IntPtr hdc,
        int xDest,
        int yDest,
        int destWidth,
        int destHeight,
        int xSrc,
        int ySrc,
        int srcWidth,
        int srcHeight,
        IntPtr lpBits,
        ref BitmapInfo lpbmi,
        uint iUsage,
        uint rop);
}
