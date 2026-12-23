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
    private static void StripRegionsFromPage(
        PdfDocument ownerDoc,
        PdfPage page,
        IReadOnlyList<PdfRect> normRedactions,
        int oneBasedPageNumber,
        bool stripNonTextContent)
    {
        if (normRedactions.Count == 0) return;

        var pageBox = GetEffectivePageBox(page);
        int pageRotate = ((page.Rotate % 360) + 360) % 360;

        CSequence sequence;
        try
        {
            sequence = ContentReader.ReadContent(page);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to parse PDF content stream on page {oneBasedPageNumber} for true redaction: {ex.Message}",
                ex);
        }

        var pageResourcesDict = ResolvePageResourcesDictionary(page);
        var rootScope = new ResourceScope(pageResourcesDict, null);
        var activeForms = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var initialState = new StripGState(Matrix2D.Identity, null, 12.0, 14.0, 0.0, 0.0, 100.0, 1.0);
        int remappedCounter = 0;
        byte[]? rawPageContent = ContainsInlineImageOperator(sequence)
            ? ReadCombinedPageContentBytes(page)
            : null;

        var result = FilterContentSequence(
            ownerDoc,
            sequence,
            rawPageContent,
            initialState,
            rootScope,
            pageBox,
            pageRotate,
            normRedactions,
            oneBasedPageNumber,
            stripNonTextContent,
            activeForms,
            ref remappedCounter);

        if (!result.Modified) return;

        if (result.RemappedXObjects.Count > 0)
        {
            EnsureDirectXObjectsRegistered(ownerDoc, page, result.RemappedXObjects);
        }

        if (result.KeptInlineImages.Count > 0)
        {
            byte[] serialized = SerializeSequenceWithInlineImages(result.Sequence, result.KeptInlineImages);
            var pdfContent = new PdfContent(ownerDoc);
            pdfContent.CreateStream(serialized);
            ownerDoc.Internals.AddObject(pdfContent);
            page.Contents.Elements.Clear();
            page.Contents.Elements.Add(pdfContent.Reference!);
        }
        else
        {
            page.Contents.ReplaceContent(result.Sequence);
        }
    }

    private static PdfDictionary? ResolvePageResourcesDictionary(PdfPage page)
    {
        var direct = page.Elements.GetDictionary("/Resources");
        if (direct is not null) return direct;

        var parent = page.Elements.GetDictionary("/Parent");
        while (parent is not null)
        {
            var inherited = parent.Elements.GetDictionary("/Resources");
            if (inherited is not null) return inherited;
            parent = parent.Elements.GetDictionary("/Parent");
        }

        return null;
    }

    private static void EnsureDirectXObjectsRegistered(
        PdfDocument ownerDoc,
        PdfPage page,
        IReadOnlyDictionary<string, PdfDictionary> remappedXObjects)
    {
        var resources = page.Elements.GetDictionary("/Resources");
        if (resources is null)
        {
            var inherited = ResolvePageResourcesDictionary(page);
            resources = inherited is not null ? inherited.Clone() : new PdfDictionary(ownerDoc);
            page.Elements["/Resources"] = resources;
        }

        var xObjects = resources.Elements.GetDictionary("/XObject");
        if (xObjects is null)
        {
            xObjects = new PdfDictionary(ownerDoc);
            resources.Elements["/XObject"] = xObjects;
        }

        foreach (var (name, dict) in remappedXObjects)
        {
            xObjects.Elements[name] = dict.Reference ?? (PdfItem)dict;
        }
    }

    private sealed class StripGState
    {
        public Matrix2D Ctm;
        public string? FontName;
        public double FontSize;
        public double Leading;
        public double CharSpacing;
        public double WordSpacing;
        public double HorizontalScale;
        public double LineWidth;

        public StripGState(
            Matrix2D ctm,
            string? fontName,
            double fontSize,
            double leading,
            double charSpacing,
            double wordSpacing,
            double horizontalScale,
            double lineWidth)
        {
            Ctm = ctm;
            FontName = fontName;
            FontSize = fontSize;
            Leading = leading;
            CharSpacing = charSpacing;
            WordSpacing = wordSpacing;
            HorizontalScale = horizontalScale;
            LineWidth = lineWidth;
        }

        public StripGState Clone() => new(Ctm, FontName, FontSize, Leading, CharSpacing, WordSpacing, HorizontalScale, LineWidth);
    }

    private sealed class ResourceScope
    {
        private readonly PdfDictionary? _resources;
        private readonly ResourceScope? _parent;
        private Dictionary<string, PdfFontMetrics>? _fonts;

        public ResourceScope(PdfDictionary? resources, ResourceScope? parent)
        {
            _resources = resources;
            _parent = parent;
        }

        public PdfDictionary? ResolveXObject(string rawName, out PdfDictionary? owningXObjectDict)
        {
            string normName = NormalizePdfName(rawName);
            var xObjDict = _resources?.Elements.GetDictionary("/XObject");
            if (xObjDict is not null)
            {
                var found = xObjDict.Elements.GetDictionary(normName);
                if (found is not null)
                {
                    owningXObjectDict = xObjDict;
                    return found;
                }
            }

            if (_parent is not null)
            {
                return _parent.ResolveXObject(normName, out owningXObjectDict);
            }

            owningXObjectDict = null;
            return null;
        }

        public bool ContainsXObjectName(string normName)
        {
            var xObjDict = _resources?.Elements.GetDictionary("/XObject");
            if (xObjDict is not null && xObjDict.Elements.ContainsKey(normName))
            {
                return true;
            }
            return _parent?.ContainsXObjectName(normName) == true;
        }

        public PdfFontMetrics? ResolveFont(string? fontName)
        {
            if (string.IsNullOrEmpty(fontName)) return null;
            string norm = NormalizePdfName(fontName);
            EnsureFontsLoaded();
            if (_fonts!.TryGetValue(norm, out var metrics))
            {
                return metrics;
            }
            return _parent?.ResolveFont(norm);
        }

        private void EnsureFontsLoaded()
        {
            if (_fonts is not null) return;
            _fonts = new Dictionary<string, PdfFontMetrics>(StringComparer.Ordinal);
            var fontDict = _resources?.Elements.GetDictionary("/Font");
            if (fontDict is null) return;

            foreach (string key in fontDict.Elements.Keys)
            {
                var f = fontDict.Elements.GetDictionary(key);
                if (f is null) continue;
                _fonts[NormalizePdfName(key)] = PdfFontMetrics.FromPdfDictionary(f);
            }
        }

        private static string NormalizePdfName(string name) =>
            name.StartsWith('/') ? name : "/" + name;
    }

    private sealed class PdfFontMetrics
    {
        public bool IsTwoByte { get; init; }
        public double WidthScale { get; init; } = 0.001;
        public double DefaultWidth { get; init; } = 550.0;
        public Dictionary<int, double>? Widths { get; init; }

        public static readonly PdfFontMetrics Default = new()
        {
            IsTwoByte = false,
            WidthScale = 0.001,
            DefaultWidth = 550.0,
            Widths = null
        };

        public double GetAdvanceTextSpace(int code, double absFontSize, double charSpacing, double wordSpacing, double horizontalScaleRatio, double fontSizeSign)
        {
            double widthUnits = Widths is not null && Widths.TryGetValue(code, out double w)
                ? w
                : DefaultWidth;
            double tw = !IsTwoByte && code == 32 ? wordSpacing : 0.0;
            double signedFontSize = fontSizeSign * absFontSize;
            return ((widthUnits * WidthScale * signedFontSize) + charSpacing + tw) * horizontalScaleRatio;
        }

        public static PdfFontMetrics FromPdfDictionary(PdfDictionary fontDict)
        {
            string subtype = fontDict.Elements.GetName("/Subtype");
            if (string.Equals(subtype, "/Type0", StringComparison.Ordinal))
            {
                double dw = 1000.0;
                Dictionary<int, double>? cidWidths = null;

                var descArr = fontDict.Elements.GetArray("/DescendantFonts");
                var cidFont = descArr is { Elements.Count: > 0 } ? ResolveDictionary(descArr.Elements[0]) : null;
                if (cidFont is not null)
                {
                    if (TryGetDictNumber(cidFont, "/DW", out double parsedDw))
                    {
                        dw = parsedDw;
                    }

                    var wArr = cidFont.Elements.GetArray("/W");
                    if (wArr is not null)
                    {
                        cidWidths = ParseCidWidthArray(wArr);
                    }
                }

                return new PdfFontMetrics
                {
                    IsTwoByte = true,
                    WidthScale = 0.001,
                    DefaultWidth = dw,
                    Widths = cidWidths
                };
            }

            double scale = 0.001;
            if (string.Equals(subtype, "/Type3", StringComparison.Ordinal))
            {
                var fm = fontDict.Elements.GetArray("/FontMatrix");
                if (fm is { Elements.Count: >= 1 } && TryGetArrayNumber(fm.Elements[0], out double a) && a > 0)
                {
                    scale = a;
                }
            }

            string baseFont = fontDict.Elements.GetName("/BaseFont");
            double fallbackWidth = baseFont.Contains("Courier", StringComparison.OrdinalIgnoreCase) ? 600.0 : 550.0;

            var descriptor = fontDict.Elements.GetDictionary("/FontDescriptor");
            if (descriptor is not null && TryGetDictNumber(descriptor, "/MissingWidth", out double missingW) && missingW > 0)
            {
                fallbackWidth = missingW;
            }

            Dictionary<int, double>? simpleWidths = null;
            var widthsArr = fontDict.Elements.GetArray("/Widths");
            if (widthsArr is not null && widthsArr.Elements.Count > 0)
            {
                int firstChar = fontDict.Elements.GetInteger("/FirstChar");
                simpleWidths = new Dictionary<int, double>(widthsArr.Elements.Count);
                for (int i = 0; i < widthsArr.Elements.Count; i++)
                {
                    if (TryGetArrayNumber(widthsArr.Elements[i], out double wi))
                    {
                        simpleWidths[firstChar + i] = wi;
                    }
                }
            }
            else if (!string.IsNullOrEmpty(baseFont) &&
                     !baseFont.Contains("Courier", StringComparison.OrdinalIgnoreCase))
            {
                simpleWidths = ResolveStandard14Widths(baseFont);
            }

            return new PdfFontMetrics
            {
                IsTwoByte = false,
                WidthScale = scale,
                DefaultWidth = fallbackWidth,
                Widths = simpleWidths
            };
        }

        private static readonly Lazy<Dictionary<int, double>> HelveticaWidths = new(() => BuildAsciiWidths(
        [
            278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
            556, 556, 556, 556, 556, 556, 556, 556, 556, 556,
            278, 278, 584, 584, 584, 556, 1015,
            667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611,
            278, 278, 278, 469, 556, 333,
            556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500,
            334, 260, 334, 584
        ]));

        private static readonly Lazy<Dictionary<int, double>> HelveticaBoldWidths = new(() => BuildAsciiWidths(
        [
            278, 333, 474, 556, 556, 889, 722, 238, 333, 333, 389, 584, 278, 333, 278, 278,
            556, 556, 556, 556, 556, 556, 556, 556, 556, 556,
            333, 333, 584, 584, 584, 611, 975,
            722, 722, 722, 722, 667, 611, 778, 722, 278, 556, 722, 611, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611,
            333, 278, 333, 584, 556, 333,
            556, 611, 556, 611, 556, 333, 611, 611, 278, 278, 556, 278, 889, 611, 611, 611, 611, 389, 556, 333, 611, 556, 778, 556, 556, 500,
            389, 280, 389, 584
        ]));

        private static readonly Lazy<Dictionary<int, double>> TimesRomanWidths = new(() => BuildAsciiWidths(
        [
            250, 333, 408, 500, 500, 833, 778, 180, 333, 333, 500, 564, 250, 333, 250, 278,
            500, 500, 500, 500, 500, 500, 500, 500, 500, 500,
            278, 278, 564, 564, 564, 444, 921,
            722, 667, 667, 722, 611, 556, 722, 722, 333, 389, 722, 611, 889, 722, 722, 556, 722, 667, 556, 611, 722, 722, 944, 722, 722, 611,
            333, 278, 333, 469, 500, 333,
            444, 500, 444, 500, 444, 333, 500, 500, 278, 278, 500, 278, 778, 500, 500, 500, 500, 333, 389, 278, 500, 500, 722, 500, 500, 444,
            480, 200, 480, 541
        ]));

        private static readonly Lazy<Dictionary<int, double>> TimesBoldWidths = new(() => BuildAsciiWidths(
        [
            250, 333, 555, 500, 500, 1000, 833, 278, 333, 333, 500, 570, 250, 333, 250, 278,
            500, 500, 500, 500, 500, 500, 500, 500, 500, 500,
            333, 333, 570, 570, 570, 500, 930,
            722, 667, 722, 722, 667, 611, 778, 778, 389, 500, 778, 667, 944, 722, 778, 611, 778, 722, 556, 667, 722, 722, 1000, 722, 722, 667,
            333, 278, 333, 581, 500, 333,
            500, 556, 444, 556, 444, 333, 500, 556, 278, 333, 556, 278, 833, 556, 500, 556, 556, 444, 389, 333, 556, 500, 722, 500, 500, 444,
            394, 220, 394, 520
        ]));

        private static Dictionary<int, double> BuildAsciiWidths(ReadOnlySpan<short> widths)
        {
            var dict = new Dictionary<int, double>(widths.Length);
            for (int i = 0; i < widths.Length; i++)
            {
                dict[32 + i] = widths[i];
            }
            return dict;
        }

        private static Dictionary<int, double>? ResolveStandard14Widths(string baseFont)
        {
            string clean = baseFont.TrimStart('/');
            if (clean.Length > 7 && clean[6] == '+')
            {
                clean = clean[7..];
            }
            bool isBold = clean.Contains("Bold", StringComparison.OrdinalIgnoreCase);

            if (clean.Contains("Helvetica", StringComparison.OrdinalIgnoreCase) ||
                clean.Contains("Arial", StringComparison.OrdinalIgnoreCase))
            {
                return isBold ? HelveticaBoldWidths.Value : HelveticaWidths.Value;
            }
            if (clean.Contains("Times", StringComparison.OrdinalIgnoreCase))
            {
                return isBold ? TimesBoldWidths.Value : TimesRomanWidths.Value;
            }
            return null;
        }

        private static Dictionary<int, double> ParseCidWidthArray(PdfArray wArr)
        {
            var map = new Dictionary<int, double>();
            int i = 0;
            while (i < wArr.Elements.Count)
            {
                if (!TryGetArrayInt(wArr.Elements[i], out int cStart))
                {
                    i++;
                    continue;
                }

                if (i + 1 >= wArr.Elements.Count) break;
                var next = ResolveItem(wArr.Elements[i + 1]);
                if (next is PdfArray subArr)
                {
                    for (int j = 0; j < subArr.Elements.Count; j++)
                    {
                        if (TryGetArrayNumber(subArr.Elements[j], out double w))
                        {
                            map[cStart + j] = w;
                        }
                    }
                    i += 2;
                }
                else if (i + 2 < wArr.Elements.Count &&
                    TryGetArrayInt(wArr.Elements[i + 1], out int cEnd) &&
                    TryGetArrayNumber(wArr.Elements[i + 2], out double rangeW))
                {
                    int limit = Math.Min(cEnd, cStart + 65535);
                    for (int c = cStart; c <= limit; c++)
                    {
                        map[c] = rangeW;
                    }
                    i += 3;
                }
                else
                {
                    i++;
                }
            }
            return map;
        }

        private static PdfItem? ResolveItem(PdfItem? item) =>
            item is PdfReference r ? r.Value : item;

        private static bool TryGetDictNumber(PdfDictionary dict, string key, out double val)
        {
            var item = ResolveItem(dict.Elements[key]);
            return TryGetArrayNumber(item, out val);
        }

        private static bool TryGetArrayNumber(PdfItem? item, out double val)
        {
            item = ResolveItem(item);
            switch (item)
            {
                case PdfInteger pi:
                    val = pi.Value;
                    return true;
                case PdfReal pr:
                    val = pr.Value;
                    return true;
                default:
                    val = 0;
                    return false;
            }
        }

        private static bool TryGetArrayInt(PdfItem? item, out int val)
        {
            item = ResolveItem(item);
            if (item is PdfInteger pi)
            {
                val = pi.Value;
                return true;
            }
            val = 0;
            return false;
        }
    }

    private sealed class SequenceFilterResult
    {
        public CSequence Sequence { get; init; } = new();
        public bool Modified { get; init; }
        public Dictionary<string, PdfDictionary> RemappedXObjects { get; init; } = new(StringComparer.Ordinal);
        public Dictionary<COperator, byte[]> KeptInlineImages { get; init; } = new(ReferenceEqualityComparer.Instance);
    }

    private readonly record struct PathSegment(double X1, double Y1, double X2, double Y2);


    private static PdfDictionary CloneFormWithFilteredContent(
        PdfDocument ownerDoc,
        PdfDictionary originalForm,
        CSequence filteredSequence,
        IReadOnlyDictionary<COperator, byte[]> keptInlineImages,
        IReadOnlyDictionary<string, PdfDictionary> childRemappedXObjects)
    {
        var cloned = originalForm.Clone();
        byte[] newContent = keptInlineImages.Count > 0
            ? SerializeSequenceWithInlineImages(filteredSequence, keptInlineImages)
            : filteredSequence.ToContent();
        if (cloned.Stream is not null)
        {
            cloned.Stream.Value = newContent;
        }
        else
        {
            cloned.CreateStream(newContent);
        }

        cloned.Elements.Remove("/Filter");
        cloned.Elements.Remove("/DecodeParms");
        cloned.Elements.SetInteger("/Length", newContent.Length);

        if (childRemappedXObjects.Count > 0)
        {
            var origRes = originalForm.Elements.GetDictionary("/Resources");
            var clonedRes = origRes is not null ? origRes.Clone() : new PdfDictionary(ownerDoc);
            var origXObjs = origRes?.Elements.GetDictionary("/XObject");
            var clonedXObjs = origXObjs is not null ? origXObjs.Clone() : new PdfDictionary(ownerDoc);

            foreach (var (name, dict) in childRemappedXObjects)
            {
                clonedXObjs.Elements[name] = dict.Reference ?? (PdfItem)dict;
            }

            clonedRes.Elements["/XObject"] = clonedXObjs;
            cloned.Elements["/Resources"] = clonedRes;
        }

        ownerDoc.Internals.AddObject(cloned);
        return cloned;
    }

    private static bool ContainsInlineImageOperator(CSequence sequence)
    {
        foreach (var obj in sequence)
        {
            if (obj is COperator op && string.Equals(op.OpCode.Name, "BI", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static byte[] ReadCombinedPageContentBytes(PdfPage page)
    {
        using var ms = new MemoryStream();
        foreach (var item in page.Contents.Elements)
        {
            var dict = ResolveDictionary(item);
            if (dict?.Stream is not null)
            {
                byte[] part = dict.Stream.UnfilteredValue;
                if (part.Length > 0)
                {
                    ms.Write(part);
                    ms.WriteByte((byte)'\n');
                }
            }
        }
        return ms.ToArray();
    }

    private static List<byte[]> ExtractInlineImageSpans(byte[] raw)
    {
        static bool IsWs(byte b) => b is 0 or 9 or 10 or 12 or 13 or 32;
        static bool IsDelim(byte b) => b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

        static string? NextToken(byte[] data, ref int pos, out int tokStart)
        {
            tokStart = pos;
            while (pos < data.Length)
            {
                byte b = data[pos];
                if (IsWs(b))
                {
                    pos++;
                    continue;
                }
                if (b == (byte)'%')
                {
                    while (pos < data.Length && data[pos] != (byte)'\n' && data[pos] != (byte)'\r') pos++;
                    continue;
                }
                if (b == (byte)'(')
                {
                    pos++;
                    int depth = 1;
                    while (pos < data.Length && depth > 0)
                    {
                        byte c = data[pos++];
                        if (c == (byte)'\\' && pos < data.Length)
                        {
                            pos++;
                        }
                        else if (c == (byte)'(')
                        {
                            depth++;
                        }
                        else if (c == (byte)')')
                        {
                            depth--;
                        }
                    }
                    continue;
                }
                if (b == (byte)'<')
                {
                    if (pos + 1 < data.Length && data[pos + 1] == (byte)'<')
                    {
                        pos += 2;
                    }
                    else
                    {
                        pos++;
                        while (pos < data.Length && data[pos] != (byte)'>') pos++;
                        if (pos < data.Length) pos++;
                    }
                    continue;
                }
                if (b == (byte)'>')
                {
                    pos += (pos + 1 < data.Length && data[pos + 1] == (byte)'>') ? 2 : 1;
                    continue;
                }
                if (b == (byte)'/')
                {
                    pos++;
                    while (pos < data.Length && !IsWs(data[pos]) && !IsDelim(data[pos])) pos++;
                    continue;
                }
                if (IsDelim(b))
                {
                    pos++;
                    continue;
                }

                tokStart = pos;
                while (pos < data.Length && !IsWs(data[pos]) && !IsDelim(data[pos])) pos++;
                return System.Text.Encoding.ASCII.GetString(data, tokStart, pos - tokStart);
            }
            return null;
        }

        var slices = new List<byte[]>();
        int p = 0;
        while (p < raw.Length)
        {
            string? tok = NextToken(raw, ref p, out int biStart);
            if (tok is null) break;
            if (!string.Equals(tok, "BI", StringComparison.Ordinal)) continue;

            bool foundId = false;
            while (p < raw.Length)
            {
                string? innerTok = NextToken(raw, ref p, out _);
                if (innerTok is null) break;
                if (string.Equals(innerTok, "ID", StringComparison.Ordinal))
                {
                    foundId = true;
                    break;
                }
            }

            if (!foundId) break;

            int afterId = p;
            int scan = afterId + 1;
            bool foundEi = false;
            while (scan + 1 < raw.Length)
            {
                if (IsWs(raw[scan - 1]) &&
                    raw[scan] == (byte)'E' &&
                    raw[scan + 1] == (byte)'I' &&
                    (scan + 2 >= raw.Length || IsWs(raw[scan + 2]) || raw[scan + 2] == (byte)'%'))
                {
                    int eiEnd = scan + 2;
                    slices.Add(raw[biStart..eiEnd]);
                    p = eiEnd;
                    foundEi = true;
                    break;
                }
                scan++;
            }

            if (!foundEi) break;
        }

        return slices;
    }

    private static byte[] SerializeSequenceWithInlineImages(
        CSequence sequence,
        IReadOnlyDictionary<COperator, byte[]> keptInlineImages)
    {
        using var ms = new MemoryStream();
        var chunk = new CSequence();
        bool skippingEiAfterBi = false;

        void FlushChunk()
        {
            if (chunk.Count == 0) return;
            byte[] bytes = chunk.ToContent();
            if (bytes.Length > 0)
            {
                ms.Write(bytes);
                if (bytes[^1] != (byte)'\n') ms.WriteByte((byte)'\n');
            }
            chunk.Clear();
        }

        foreach (var obj in sequence)
        {
            if (obj is COperator op)
            {
                string name = op.OpCode.Name;
                if (skippingEiAfterBi)
                {
                    if (name == "EI")
                    {
                        skippingEiAfterBi = false;
                    }
                    continue;
                }

                if (name == "BI" && keptInlineImages.TryGetValue(op, out byte[]? rawSlice))
                {
                    FlushChunk();
                    ms.Write(rawSlice);
                    ms.WriteByte((byte)'\n');
                    skippingEiAfterBi = true;
                    continue;
                }
            }

            if (!skippingEiAfterBi)
            {
                chunk.Add(obj);
            }
        }

        FlushChunk();
        return ms.ToArray();
    }

}
