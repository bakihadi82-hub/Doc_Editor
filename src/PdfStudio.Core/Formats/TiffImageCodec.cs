using SkiaSharp;

namespace PdfStudio.Core.Formats;

/// <summary>
/// Pure-C# baseline multi-page TIFF IFD decoder (little-endian II &amp; big-endian MM,
/// uncompressed &amp; PackBits RGB/RGBA/Grayscale 8-bit) plus multi-page writer for tests and conversions.
/// </summary>
public static class TiffImageCodec
{
    public static List<SKBitmap> DecodePages(byte[] bytes)
    {
        var pages = new List<SKBitmap>();
        if (bytes.Length < 8) return pages;

        bool littleEndian = bytes[0] == (byte)'I' && bytes[1] == (byte)'I';
        bool bigEndian = bytes[0] == (byte)'M' && bytes[1] == (byte)'M';
        if (!littleEndian && !bigEndian) return pages;

        ushort magic = ReadU16(bytes, 2, littleEndian);
        if (magic != 42) return pages;

        uint ifdOffset = ReadU32(bytes, 4, littleEndian);
        var visited = new HashSet<uint>();
        while (ifdOffset != 0 && ifdOffset + 2 <= bytes.Length && visited.Add(ifdOffset))
        {
            ushort entryCount = ReadU16(bytes, (int)ifdOffset, littleEndian);
            int width = 0, height = 0, compression = 1, samplesPerPixel = 1, photometric = 2;
            uint[] bitsPerSample = [8];
            uint[] stripOffsets = [];
            uint[] stripByteCounts = [];
            int rowsPerStrip = int.MaxValue;

            int entryPos = (int)ifdOffset + 2;
            for (int i = 0; i < entryCount && entryPos + 12 <= bytes.Length; i++, entryPos += 12)
            {
                ushort tag = ReadU16(bytes, entryPos, littleEndian);
                ushort fieldType = ReadU16(bytes, entryPos + 2, littleEndian);
                uint count = ReadU32(bytes, entryPos + 4, littleEndian);
                uint[] vals = ReadValues(bytes, entryPos + 8, fieldType, count, littleEndian);
                if (vals.Length == 0) continue;

                switch (tag)
                {
                    case 256: width = (int)vals[0]; break;
                    case 257: height = (int)vals[0]; break;
                    case 258: bitsPerSample = vals; break;
                    case 259: compression = (int)vals[0]; break;
                    case 262: photometric = (int)vals[0]; break;
                    case 273: stripOffsets = vals; break;
                    case 277: samplesPerPixel = (int)vals[0]; break;
                    case 278: rowsPerStrip = (int)vals[0]; break;
                    case 279: stripByteCounts = vals; break;
                }
            }

            if (width > 0 && height > 0 && stripOffsets.Length > 0 &&
                bitsPerSample.All(b => b == 8) && compression is 1 or 32773)
            {
                var bmp = DecodeIfdBitmap(bytes, width, height, compression, samplesPerPixel, photometric, rowsPerStrip, stripOffsets, stripByteCounts);
                if (bmp is not null) pages.Add(bmp);
            }

            if (entryPos + 4 > bytes.Length) break;
            ifdOffset = ReadU32(bytes, entryPos, littleEndian);
        }

        return pages;
    }

    public static byte[] EncodeMultiPageRgba(IReadOnlyList<SKBitmap> pages)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        // Header: little-endian 'II', magic 42, first IFD offset
        bw.Write((byte)'I');
        bw.Write((byte)'I');
        bw.Write((ushort)42);
        bw.Write(0u); // patched below

        var ifdOffsets = new List<uint>();
        long nextIfdPatchPos = 4;

        foreach (var page in pages)
        {
            using var rgba = page.Copy(SKColorType.Rgba8888);
            int w = rgba.Width;
            int h = rgba.Height;
            int rowBytes = w * 4;
            byte[] pixels = new byte[rowBytes * h];
            nint src = rgba.GetPixels();
            for (int y = 0; y < h; y++)
                System.Runtime.InteropServices.Marshal.Copy(src + y * rgba.RowBytes, pixels, y * rowBytes, rowBytes);

            uint pixelOffset = (uint)ms.Position;
            bw.Write(pixels);

            uint bpsOffset = (uint)ms.Position;
            bw.Write((ushort)8);
            bw.Write((ushort)8);
            bw.Write((ushort)8);
            bw.Write((ushort)8);

            uint ifdOffset = (uint)ms.Position;
            ms.Position = nextIfdPatchPos;
            bw.Write(ifdOffset);
            ms.Position = ifdOffset;
            ifdOffsets.Add(ifdOffset);

            // 10 IFD entries (sorted ascending by tag per TIFF 6.0 spec)
            bw.Write((ushort)10);
            WriteEntry(bw, 256, 4, 1, (uint)w);               // ImageWidth
            WriteEntry(bw, 257, 4, 1, (uint)h);               // ImageLength
            WriteEntry(bw, 258, 3, 4, bpsOffset);             // BitsPerSample
            WriteEntry(bw, 259, 3, 1, 1);                     // Compression = None
            WriteEntry(bw, 262, 3, 1, 2);                     // Photometric = RGB
            WriteEntry(bw, 273, 4, 1, pixelOffset);           // StripOffsets
            WriteEntry(bw, 277, 3, 1, 4);                     // SamplesPerPixel
            WriteEntry(bw, 278, 4, 1, (uint)h);               // RowsPerStrip
            WriteEntry(bw, 279, 4, 1, (uint)pixels.Length);   // StripByteCounts
            WriteEntry(bw, 338, 3, 1, 2);                     // ExtraSamples = Unassociated alpha

            nextIfdPatchPos = ms.Position;
            bw.Write(0u); // Next IFD offset (patched on next page)
        }

        return ms.ToArray();
    }

    private static void WriteEntry(BinaryWriter bw, ushort tag, ushort type, uint count, uint valueOrOffset)
    {
        bw.Write(tag);
        bw.Write(type);
        bw.Write(count);
        bw.Write(valueOrOffset);
    }

    private static SKBitmap? DecodeIfdBitmap(
        byte[] bytes, int width, int height, int compression, int samplesPerPixel, int photometric,
        int rowsPerStrip, uint[] stripOffsets, uint[] stripByteCounts)
    {
        var bmp = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        int expectedRowBytes = width * samplesPerPixel;
        byte[] rgbaRow = new byte[width * 4];
        int currentY = 0;

        for (int s = 0; s < stripOffsets.Length && currentY < height; s++)
        {
            int offset = (int)stripOffsets[s];
            int byteCount = s < stripByteCounts.Length ? (int)stripByteCounts[s] : Math.Max(0, bytes.Length - offset);
            if (offset < 0 || offset >= bytes.Length) break;
            int avail = Math.Min(byteCount, bytes.Length - offset);
            var rawSlice = bytes.AsSpan(offset, avail);

            byte[] decoded = compression == 32773
                ? DecompressPackBits(rawSlice, expectedRowBytes * Math.Min(rowsPerStrip, height - currentY))
                : rawSlice.ToArray();

            int rowsInStrip = Math.Min(Math.Min(rowsPerStrip, height - currentY), decoded.Length / Math.Max(1, expectedRowBytes));
            for (int ry = 0; ry < rowsInStrip; ry++, currentY++)
            {
                int srcOff = ry * expectedRowBytes;
                for (int x = 0; x < width; x++)
                {
                    int si = srcOff + x * samplesPerPixel;
                    int di = x * 4;
                    if (samplesPerPixel >= 4)
                    {
                        rgbaRow[di] = decoded[si];
                        rgbaRow[di + 1] = decoded[si + 1];
                        rgbaRow[di + 2] = decoded[si + 2];
                        rgbaRow[di + 3] = decoded[si + 3];
                    }
                    else if (samplesPerPixel == 3)
                    {
                        rgbaRow[di] = decoded[si];
                        rgbaRow[di + 1] = decoded[si + 1];
                        rgbaRow[di + 2] = decoded[si + 2];
                        rgbaRow[di + 3] = 255;
                    }
                    else
                    {
                        byte g = decoded[si];
                        if (photometric == 0) g = (byte)(255 - g); // WhiteIsZero
                        rgbaRow[di] = g;
                        rgbaRow[di + 1] = g;
                        rgbaRow[di + 2] = g;
                        rgbaRow[di + 3] = samplesPerPixel == 2 ? decoded[si + 1] : (byte)255;
                    }
                }
                System.Runtime.InteropServices.Marshal.Copy(rgbaRow, 0, bmp.GetPixels() + currentY * bmp.RowBytes, rgbaRow.Length);
            }
        }
        return bmp;
    }

    private static byte[] DecompressPackBits(ReadOnlySpan<byte> input, int expectedLength)
    {
        var output = new List<byte>(Math.Max(64, expectedLength));
        int i = 0;
        while (i < input.Length && output.Count < expectedLength)
        {
            sbyte header = unchecked((sbyte)input[i++]);
            if (header >= 0)
            {
                int count = header + 1;
                for (int j = 0; j < count && i < input.Length; j++) output.Add(input[i++]);
            }
            else if (header > -128)
            {
                int count = 1 - header;
                if (i >= input.Length) break;
                byte val = input[i++];
                for (int j = 0; j < count; j++) output.Add(val);
            }
        }
        return output.ToArray();
    }

    private static uint[] ReadValues(byte[] bytes, int valueFieldPos, ushort fieldType, uint count, bool le)
    {
        int elemSize = fieldType switch { 1 or 2 or 6 or 7 => 1, 3 or 8 => 2, 4 or 9 => 4, _ => 0 };
        if (elemSize == 0 || count == 0 || count > 65536) return [];

        long totalBytes = (long)elemSize * count;
        int dataPos = totalBytes <= 4 ? valueFieldPos : (int)ReadU32(bytes, valueFieldPos, le);
        if (dataPos < 0 || dataPos + totalBytes > bytes.Length) return [];

        var vals = new uint[count];
        for (int i = 0; i < count; i++)
        {
            int p = dataPos + i * elemSize;
            vals[i] = elemSize switch
            {
                1 => bytes[p],
                2 => ReadU16(bytes, p, le),
                _ => ReadU32(bytes, p, le)
            };
        }
        return vals;
    }

    private static ushort ReadU16(byte[] b, int o, bool le) =>
        le ? (ushort)(b[o] | (b[o + 1] << 8)) : (ushort)((b[o] << 8) | b[o + 1]);

    private static uint ReadU32(byte[] b, int o, bool le) =>
        le ? (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24))
           : (uint)((b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]);
}
