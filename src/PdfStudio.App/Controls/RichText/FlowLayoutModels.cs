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

public sealed class FlowLayoutDocument : IDisposable
{
    public List<LaidOutPage> Pages { get; } = [];
    public List<LaidOutBlock> AllBlocks { get; } = [];
    public Size TotalSize { get; set; }
    public double ZoomFactor { get; set; } = 1.0;
    public FlowPageSettings PageSettings { get; set; } = new();

    private readonly List<IDisposable> _disposables = [];

    public void Track(IDisposable resource) => _disposables.Add(resource);

    public void Dispose()
    {
        foreach (var d in _disposables) d.Dispose();
        _disposables.Clear();
    }
}
