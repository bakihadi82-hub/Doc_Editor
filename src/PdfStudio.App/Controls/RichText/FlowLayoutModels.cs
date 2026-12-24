using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.Controls.RichText;

public sealed class FlowTextRunProperties : TextRunProperties
{
    public FlowTextRunProperties(
        Typeface typeface,
        double fontRenderingEmSize,
        TextDecorationCollection? textDecorations = null,
        IBrush? foregroundBrush = null,
        IBrush? backgroundBrush = null,
        BaselineAlignment baselineAlignment = BaselineAlignment.Baseline)
    {
        Typeface = typeface;
        FontRenderingEmSize = fontRenderingEmSize;
        TextDecorations = textDecorations;
        ForegroundBrush = foregroundBrush;
        BackgroundBrush = backgroundBrush;
        BaselineAlignment = baselineAlignment;
    }

    public override Typeface Typeface { get; }
    public override double FontRenderingEmSize { get; }
    public override TextDecorationCollection? TextDecorations { get; }
    public override IBrush? ForegroundBrush { get; }
    public override IBrush? BackgroundBrush { get; }
    public override BaselineAlignment BaselineAlignment { get; }
    public override System.Globalization.CultureInfo? CultureInfo => null;
    public override FontFeatureCollection? FontFeatures => null;
}

public sealed class FlowTextSource : ITextSource
{
    private readonly List<(int Start, int End, TextCharacters Chars)> _segments = [];
    private readonly TextRunProperties _defaultProps;

    public int TotalLength { get; }

    public FlowTextSource(FlowParagraphBlock para, FlowStyleSheet styles, double zoomScale = 1.0)
    {
        var style = styles.Resolve(para.StyleId);
        _defaultProps = BuildRunProps(new FlowRun(), style, zoomScale);

        int pos = 0;
        foreach (var run in para.Runs)
        {
            if (string.IsNullOrEmpty(run.Text)) continue;
            var props = BuildRunProps(run, style, zoomScale);
            _segments.Add((pos, pos + run.Text.Length, new TextCharacters(run.Text, props)));
            pos += run.Text.Length;
        }
        TotalLength = pos;
    }

    public TextRun? GetTextRun(int textSourceIndex)
    {
        if (textSourceIndex < 0 || textSourceIndex >= TotalLength)
            return new TextEndOfParagraph();

        foreach (var (start, end, chars) in _segments)
        {
            if (textSourceIndex >= start && textSourceIndex < end)
            {
                int skip = textSourceIndex - start;
                if (skip == 0) return chars;
                return new TextCharacters(chars.Text[skip..], chars.Properties);
            }
        }
        return new TextEndOfParagraph();
    }

    public static TextRunProperties BuildRunProps(FlowRun run, FlowParagraphStyle style, double zoomScale)
    {
        double ptToDip = 96.0 / 72.0;
        double basePt = run.FontSizePt ?? style.FontSizePt;
        double sizeDip = Math.Max(6.0, basePt * ptToDip * zoomScale);
        if (run.IsSuperscript || run.IsSubscript) sizeDip *= 0.68;

        var family = ResolveSafeFontFamily(run.FontFamily ?? style.FontFamily);
        var weight = (run.IsBold || style.IsBold) ? FontWeight.Bold : FontWeight.Normal;
        var fStyle = (run.IsItalic || style.IsItalic) ? FontStyle.Italic : FontStyle.Normal;
        var typeface = new Typeface(family, fStyle, weight);

        IBrush fg = ParseBrush(run.ForegroundHex ?? style.ForegroundHex, Brushes.Black);
        if (!string.IsNullOrWhiteSpace(run.HyperlinkUri) && string.IsNullOrWhiteSpace(run.ForegroundHex))
        {
            fg = new SolidColorBrush(Color.Parse("#3B5BA9"));
        }

        IBrush? bg = !string.IsNullOrWhiteSpace(run.HighlightHex)
            ? ParseBrush(run.HighlightHex, Brushes.Transparent)
            : null;

        TextDecorationCollection? decs = null;
        if (run.IsUnderline || run.IsStrikethrough)
        {
            decs = [];
            if (run.IsUnderline) decs.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
            if (run.IsStrikethrough) decs.Add(new TextDecoration { Location = TextDecorationLocation.Strikethrough });
        }

        var baseline = run.IsSuperscript
            ? BaselineAlignment.Superscript
            : run.IsSubscript
                ? BaselineAlignment.Subscript
                : BaselineAlignment.Baseline;

        return new FlowTextRunProperties(typeface, sizeDip, decs, fg, bg, baseline);
    }

    public static FontFamily ResolveSafeFontFamily(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return FontFamily.Default;
        try { return new FontFamily(name); }
        catch { return FontFamily.Default; }
    }

    public static IBrush ParseBrush(string? hex, IBrush fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { return new SolidColorBrush(Color.Parse(hex)); }
        catch { return fallback; }
    }

    public static TextAlignment ToAvaloniaAlignment(FlowTextAlignment align) => align switch
    {
        FlowTextAlignment.Center => TextAlignment.Center,
        FlowTextAlignment.Right => TextAlignment.Right,
        FlowTextAlignment.Justify => TextAlignment.Justify,
        _ => TextAlignment.Left
    };
}

public sealed class LaidOutTableCell
{
    public required int Row { get; init; }
    public required int Col { get; init; }
    public required Rect Bounds { get; init; }
    public required Rect TextBounds { get; init; }
    public required string Text { get; init; }
    public string? ShadingHex { get; init; }
    public required TextLayout Layout { get; init; }
}

public sealed class LaidOutBlock
{
    public required int BlockIndex { get; init; }
    public required Guid BlockId { get; init; }
    public required FlowBlock Block { get; init; }
    public required int PageIndex { get; init; }
    public required Rect Bounds { get; init; }
    public Rect TextBounds { get; init; }
    public TextLayout? TextLayout { get; init; }
    public string? ListMarker { get; init; }
    public Rect ListMarkerRect { get; init; }
    public string? ShadingHex { get; init; }
    public string? BorderLeftHex { get; init; }
    public string? BorderBottomHex { get; init; }
    public double FirstLineIndentDip { get; init; }
    public int SliceStartLine { get; init; }
    public int SliceEndLine { get; init; } = -1;
    public List<LaidOutTableCell> TableCells { get; } = [];
    public Bitmap? DecodedImage { get; init; }
}

public sealed class LaidOutPage
{
    public required int PageIndex { get; init; }
    public required Rect SheetRect { get; init; }
    public required Rect ContentRect { get; init; }
    public List<LaidOutBlock> Blocks { get; } = [];
}

public readonly record struct ParagraphCacheKey(
    Guid BlockId,
    int Revision,
    int WidthHalfDip,
    int ZoomPercent,
    string StyleId,
    int FirstIndentHalfDip,
    int LineHeightHalfDip,
    FlowTextAlignment Alignment);

public readonly record struct TableCellCacheKey(
    Guid BlockId,
    int Row,
    int Col,
    string Text,
    string StyleId,
    int WidthHalfDip,
    int ZoomPercent);

public readonly record struct ImageCacheKey(Guid BlockId, int ByteLength);

/// <summary>
/// Thread-confined layout cache for Avalonia TextLayout objects and decoded embedded images.
/// Eliminates full-document HarfBuzz text shaping and PNG/JPEG decoding on every keystroke.
/// </summary>
public sealed class FlowLayoutCache : IDisposable
{
    public const int MaxTextEntries = 2000;
    public const int MaxImageEntries = 256;

    private readonly Dictionary<ParagraphCacheKey, TextLayout> _paragraphs = [];
    private readonly Dictionary<TableCellCacheKey, TextLayout> _tableCells = [];
    private readonly Dictionary<ImageCacheKey, Bitmap> _images = [];

    public int LastBuildCacheHits { get; private set; }
    public int LastBuildCacheMisses { get; private set; }

    public void BeginBuild()
    {
        LastBuildCacheHits = 0;
        LastBuildCacheMisses = 0;
    }

    public bool TryGetParagraph(ParagraphCacheKey key, out TextLayout layout)
    {
        if (_paragraphs.TryGetValue(key, out layout!))
        {
            LastBuildCacheHits++;
            return true;
        }
        LastBuildCacheMisses++;
        return false;
    }

    public void StoreParagraph(ParagraphCacheKey key, TextLayout layout)
    {
        if (_paragraphs.Count >= MaxTextEntries)
        {
            foreach (var tl in _paragraphs.Values) tl.Dispose();
            _paragraphs.Clear();
        }
        if (_paragraphs.TryGetValue(key, out var existing) && !ReferenceEquals(existing, layout))
        {
            existing.Dispose();
        }
        _paragraphs[key] = layout;
    }

    public bool TryGetTableCell(TableCellCacheKey key, out TextLayout layout)
    {
        if (_tableCells.TryGetValue(key, out layout!))
        {
            LastBuildCacheHits++;
            return true;
        }
        LastBuildCacheMisses++;
        return false;
    }

    public void StoreTableCell(TableCellCacheKey key, TextLayout layout)
    {
        if (_tableCells.Count >= MaxTextEntries)
        {
            foreach (var tl in _tableCells.Values) tl.Dispose();
            _tableCells.Clear();
        }
        if (_tableCells.TryGetValue(key, out var existing) && !ReferenceEquals(existing, layout))
        {
            existing.Dispose();
        }
        _tableCells[key] = layout;
    }

    public bool TryGetImage(ImageCacheKey key, out Bitmap bitmap)
    {
        if (_images.TryGetValue(key, out bitmap!))
        {
            LastBuildCacheHits++;
            return true;
        }
        LastBuildCacheMisses++;
        return false;
    }

    public void StoreImage(ImageCacheKey key, Bitmap bitmap)
    {
        if (_images.Count >= MaxImageEntries)
        {
            foreach (var bmp in _images.Values) bmp.Dispose();
            _images.Clear();
        }
        if (_images.TryGetValue(key, out var existing) && !ReferenceEquals(existing, bitmap))
        {
            existing.Dispose();
        }
        _images[key] = bitmap;
    }

    public void Clear()
    {
        foreach (var tl in _paragraphs.Values) tl.Dispose();
        _paragraphs.Clear();
        foreach (var tl in _tableCells.Values) tl.Dispose();
        _tableCells.Clear();
        foreach (var bmp in _images.Values) bmp.Dispose();
        _images.Clear();
        LastBuildCacheHits = 0;
        LastBuildCacheMisses = 0;
    }

    public void Dispose() => Clear();
}

public sealed class FlowLayoutDocument : IDisposable
{
    public List<LaidOutPage> Pages { get; } = [];
    public List<LaidOutBlock> AllBlocks { get; } = [];
    public Dictionary<int, List<LaidOutBlock>> BlocksByIndex { get; } = [];
    public Size TotalSize { get; set; }
    public double ZoomFactor { get; set; } = 1.0;
    public FlowPageSettings PageSettings { get; set; } = new();

    private readonly List<IDisposable> _disposables = [];

    public void RegisterBlock(LaidOutBlock block)
    {
        AllBlocks.Add(block);
        if (!BlocksByIndex.TryGetValue(block.BlockIndex, out var list))
        {
            list = new List<LaidOutBlock>(1);
            BlocksByIndex[block.BlockIndex] = list;
        }
        list.Add(block);
    }

    public IReadOnlyList<LaidOutBlock> GetBlockSlices(int blockIndex) =>
        BlocksByIndex.TryGetValue(blockIndex, out var list) ? list : Array.Empty<LaidOutBlock>();

    public void Track(IDisposable resource) => _disposables.Add(resource);

    public void Dispose()
    {
        foreach (var d in _disposables) d.Dispose();
        _disposables.Clear();
    }
}
