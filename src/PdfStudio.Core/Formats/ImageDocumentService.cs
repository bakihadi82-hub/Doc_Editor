using SkiaSharp;
using Svg.Skia;

namespace PdfStudio.Core.Formats;

public sealed class ImageDocumentData : IDisposable
{
    public List<SKBitmap> Frames { get; } = [];
    public List<int> FrameDelaysMs { get; } = [];
    public bool IsAnimatedGif { get; set; }
    public bool IsMultiPageTiff { get; set; }
    public bool IsVectorSvg { get; set; }

    public void Dispose()
    {
        foreach (var frame in Frames) frame.Dispose();
        Frames.Clear();
    }
}

public static class ImageDocumentService
{
    public static async Task<SKBitmap> LoadAsync(string filePath, CancellationToken ct = default)
    {
        using var data = await LoadDocumentAsync(filePath, ct).ConfigureAwait(false);
        if (data.Frames.Count == 0)
            throw new InvalidDataException($"Could not decode image: {Path.GetFileName(filePath)}");
        var first = data.Frames[0];
        data.Frames.RemoveAt(0);
        return first;
    }

    public static Task<ImageDocumentData> LoadDocumentAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            byte[] bytes = File.ReadAllBytes(filePath);
            var doc = new ImageDocumentData();

            if (ext == ".svg")
            {
                doc.IsVectorSvg = true;
                doc.Frames.Add(DecodeSvg(bytes, filePath));
                doc.FrameDelaysMs.Add(0);
                return doc;
            }

            if (ext is ".tiff" or ".tif")
            {
                var pages = TiffImageCodec.DecodePages(bytes);
                if (pages.Count > 0)
                {
                    doc.IsMultiPageTiff = pages.Count > 1;
                    doc.Frames.AddRange(pages);
                    doc.FrameDelaysMs.AddRange(Enumerable.Repeat(0, pages.Count));
                    return doc;
                }
            }

            if (ext == ".gif")
            {
                var (frames, delays) = DecodeGifFrames(bytes, filePath);
                if (frames.Count > 0)
                {
                    doc.IsAnimatedGif = frames.Count > 1;
                    doc.Frames.AddRange(frames);
                    doc.FrameDelaysMs.AddRange(delays);
                    return doc;
                }
            }

            // Standard raster decode with EXIF orientation auto-fix.
            using var skData = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(skData);
            if (codec is not null)
            {
                var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                var raw = new SKBitmap(info);
                var res = codec.GetPixels(info, raw.GetPixels());
                if (res == SKCodecResult.Success || res == SKCodecResult.IncompleteInput)
                {
                    var oriented = ApplyExifOrientation(raw, codec.EncodedOrigin);
                    if (!ReferenceEquals(oriented, raw)) raw.Dispose();
                    doc.Frames.Add(oriented);
                    doc.FrameDelaysMs.Add(0);
                    return doc;
                }
                raw.Dispose();
            }

            var fallback = SKBitmap.Decode(bytes)
                           ?? throw new InvalidDataException($"Could not decode image: {Path.GetFileName(filePath)}");
            doc.Frames.Add(fallback);
            doc.FrameDelaysMs.Add(0);
            return doc;
        }, ct);
    }

    private static SKBitmap DecodeSvg(byte[] bytes, string filePath)
    {
        using var svg = new SKSvg();
        using var ms = new MemoryStream(bytes, writable: false);
        svg.Load(ms);
        var pic = svg.Picture ?? throw new InvalidDataException($"Could not decode SVG vector image: {Path.GetFileName(filePath)}");

        var bounds = pic.CullRect;
        float w = Math.Max(1f, bounds.Width);
        float h = Math.Max(1f, bounds.Height);
        float scale = 1f;
        float maxEdge = Math.Max(w, h);
        if (maxEdge < 1024f) scale = 1024f / maxEdge;
        else if (maxEdge > 4096f) scale = 4096f / maxEdge;

        int outW = Math.Max(16, (int)Math.Ceiling(w * scale));
        int outH = Math.Max(16, (int)Math.Ceiling(h * scale));
        var bmp = new SKBitmap(outW, outH, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(scale);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(pic);
        return bmp;
    }

    private static (List<SKBitmap> Frames, List<int> Delays) DecodeGifFrames(byte[] bytes, string filePath)
    {
        var frames = new List<SKBitmap>();
        var delays = new List<int>();
        using var skData = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(skData);
        if (codec is null) return (frames, delays);

        int count = Math.Max(1, codec.FrameCount);
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var frameInfos = codec.FrameInfo;

        SKBitmap? prior = null;
        for (int i = 0; i < count; i++)
        {
            var bmp = new SKBitmap(info);
            var opts = new SKCodecOptions(i, prior is not null ? Math.Max(0, i - 1) : -1);
            if (prior is not null)
            {
                using var c = new SKCanvas(bmp);
                c.DrawBitmap(prior, 0, 0);
            }
            var res = codec.GetPixels(info, bmp.GetPixels(), opts);
            if (res != SKCodecResult.Success && res != SKCodecResult.IncompleteInput)
            {
                bmp.Dispose();
                if (i == 0) break;
                continue;
            }
            prior = bmp;
            frames.Add(bmp);
            int delay = frameInfos is not null && i < frameInfos.Length && frameInfos[i].Duration > 0
                ? frameInfos[i].Duration
                : 100;
            delays.Add(delay);
        }

        if (frames.Count == 0)
        {
            var single = SKBitmap.Decode(bytes)
                         ?? throw new InvalidDataException($"Could not decode GIF image: {Path.GetFileName(filePath)}");
            frames.Add(single);
            delays.Add(0);
        }

        return (frames, delays);
    }

    private static SKBitmap ApplyExifOrientation(SKBitmap src, SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => FlipHorizontal(src),
        SKEncodedOrigin.BottomRight => Rotate180(src),
        SKEncodedOrigin.BottomLeft => FlipVertical(src),
        SKEncodedOrigin.LeftTop => Transpose(src),
        SKEncodedOrigin.RightTop => Rotate90Cw(src),
        SKEncodedOrigin.RightBottom => Transverse(src),
        SKEncodedOrigin.LeftBottom => Rotate90Ccw(src),
        _ => src
    };

    private static SKBitmap Rotate180(SKBitmap src)
    {
        var bmp = new SKBitmap(src.Width, src.Height, src.ColorType, src.AlphaType);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(src.Width, src.Height);
        canvas.RotateDegrees(180);
        canvas.DrawBitmap(src, 0, 0);
        return bmp;
    }

    private static SKBitmap Transpose(SKBitmap src)
    {
        using var flipped = FlipHorizontal(src);
        return Rotate90Ccw(flipped);
    }

    private static SKBitmap Transverse(SKBitmap src)
    {
        using var flipped = FlipHorizontal(src);
        return Rotate90Cw(flipped);
    }

    public static SKBitmap CloneBitmap(SKBitmap source)
    {
        var copy = new SKBitmap(source.Width, source.Height, source.ColorType, source.AlphaType);
        source.CopyTo(copy);
        return copy;
    }

    public static SKBitmap Rotate90Cw(SKBitmap source)
    {
        var rotated = new SKBitmap(source.Height, source.Width, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(rotated);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(source.Height, 0);
        canvas.RotateDegrees(90);
        canvas.DrawBitmap(source, 0, 0);
        return rotated;
    }

    public static SKBitmap Rotate90Ccw(SKBitmap source)
    {
        var rotated = new SKBitmap(source.Height, source.Width, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(rotated);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(0, source.Width);
        canvas.RotateDegrees(-90);
        canvas.DrawBitmap(source, 0, 0);
        return rotated;
    }

    public static SKBitmap FlipHorizontal(SKBitmap source)
    {
        var flipped = new SKBitmap(source.Width, source.Height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(flipped);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(-1, 1, source.Width * 0.5f, 0);
        canvas.DrawBitmap(source, 0, 0);
        return flipped;
    }

    public static SKBitmap FlipVertical(SKBitmap source)
    {
        var flipped = new SKBitmap(source.Width, source.Height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(flipped);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(1, -1, 0, source.Height * 0.5f);
        canvas.DrawBitmap(source, 0, 0);
        return flipped;
    }

    public static SKBitmap Crop(SKBitmap source, SKRectI cropRect)
    {
        int left = Math.Clamp(cropRect.Left, 0, Math.Max(0, source.Width - 1));
        int top = Math.Clamp(cropRect.Top, 0, Math.Max(0, source.Height - 1));
        int right = Math.Clamp(cropRect.Right, left + 1, source.Width);
        int bottom = Math.Clamp(cropRect.Bottom, top + 1, source.Height);

        int w = Math.Max(1, right - left);
        int h = Math.Max(1, bottom - top);

        var cropped = new SKBitmap(w, h, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(cropped);
        canvas.Clear(SKColors.Transparent);
        canvas.DrawBitmap(source, new SKRect(left, top, right, bottom), new SKRect(0, 0, w, h));
        return cropped;
    }

    public static SKBitmap Resize(SKBitmap source, int width, int height)
    {
        int w = Math.Clamp(width, 1, 16384);
        int h = Math.Clamp(height, 1, 16384);
        var info = new SKImageInfo(w, h, source.ColorType, source.AlphaType);
        var sampling = new SKSamplingOptions(SKCubicResampler.CatmullRom);
        var resized = source.Resize(info, sampling) ?? throw new InvalidOperationException("Image resize failed.");
        return resized;
    }

    public static byte[] EncodeBytes(SKBitmap bitmap, string extension)
    {
        string ext = extension.Trim().ToLowerInvariant();
        if (ext == ".bmp") return EncodeBmp(bitmap);

        var fmt = ext switch
        {
            ".jpg" or ".jpeg" => SKEncodedImageFormat.Jpeg,
            ".webp" => SKEncodedImageFormat.Webp,
            _ => SKEncodedImageFormat.Png
        };

        int quality = fmt == SKEncodedImageFormat.Png ? 100 : 95;
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(fmt, quality);
        if (data is null)
            throw new InvalidOperationException($"Failed to encode image as {fmt}.");
        return data.ToArray();
    }

    public static Task SaveAtomicAsync(string targetFilePath, SKBitmap bitmap, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            string dir = Path.GetDirectoryName(targetFilePath) ?? ".";
            Directory.CreateDirectory(dir);
            string tempPath = Path.Combine(dir, $".{Path.GetFileName(targetFilePath)}.{Guid.NewGuid():N}.tmp");

            try
            {
                byte[] encoded = EncodeBytes(bitmap, Path.GetExtension(targetFilePath));
                File.WriteAllBytes(tempPath, encoded);

                var info = new FileInfo(tempPath);
                if (!info.Exists || info.Length == 0)
                    throw new IOException("Atomic image save verification failed.");

                File.Move(tempPath, targetFilePath, overwrite: true);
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

    private static byte[] EncodeBmp(SKBitmap source)
    {
        using var bgra = source.Copy(SKColorType.Bgra8888);
        int width = bgra.Width;
        int height = bgra.Height;
        int stride = width * 4;
        int imageSize = stride * height;
        int fileSize = 54 + imageSize;

        using var ms = new MemoryStream(fileSize);
        using var bw = new BinaryWriter(ms);

        bw.Write((byte)'B');
        bw.Write((byte)'M');
        bw.Write(fileSize);
        bw.Write((short)0);
        bw.Write((short)0);
        bw.Write(54);
        bw.Write(40);
        bw.Write(width);
        bw.Write(-height);
        bw.Write((short)1);
        bw.Write((short)32);
        bw.Write(0);
        bw.Write(imageSize);
        bw.Write(2835);
        bw.Write(2835);
        bw.Write(0);
        bw.Write(0);

        byte[] rowBuffer = new byte[stride];
        nint basePtr = bgra.GetPixels();
        for (int y = 0; y < height; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(basePtr + y * bgra.RowBytes, rowBuffer, 0, stride);
            bw.Write(rowBuffer);
        }

        return ms.ToArray();
    }
}
