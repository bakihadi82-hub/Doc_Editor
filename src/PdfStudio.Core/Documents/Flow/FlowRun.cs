namespace PdfStudio.Core.Documents.Flow;

public enum FlowUnderlineStyle
{
    None,
    Single,
    Double,
    Dotted,
    Dashed
}

/// <summary>
/// Inline styled text run within a <see cref="FlowParagraphBlock"/>.
/// Null FontFamily/FontSizePt/ForegroundHex inherit from the paragraph's resolved style.
/// </summary>
public sealed class FlowRun
{
    public string Text { get; set; } = string.Empty;
    public string? FontFamily { get; set; }
    public double? FontSizePt { get; set; }
    public bool IsBold { get; set; }
    public bool IsItalic { get; set; }
    public FlowUnderlineStyle UnderlineStyle { get; set; } = FlowUnderlineStyle.None;
    public bool IsStrikethrough { get; set; }
    public bool IsSuperscript { get; set; }
    public bool IsSubscript { get; set; }
    public string? ForegroundHex { get; set; }
    public string? HighlightHex { get; set; }
    public string? HyperlinkUri { get; set; }
    public string? OriginalRunPropertiesXml { get; set; }

    public bool IsUnderline
    {
        get => UnderlineStyle != FlowUnderlineStyle.None;
        set => UnderlineStyle = value
            ? (UnderlineStyle == FlowUnderlineStyle.None ? FlowUnderlineStyle.Single : UnderlineStyle)
            : FlowUnderlineStyle.None;
    }

    public FlowRun Clone() => new()
    {
        Text = Text,
        FontFamily = FontFamily,
        FontSizePt = FontSizePt,
        IsBold = IsBold,
        IsItalic = IsItalic,
        UnderlineStyle = UnderlineStyle,
        IsStrikethrough = IsStrikethrough,
        IsSuperscript = IsSuperscript,
        IsSubscript = IsSubscript,
        ForegroundHex = ForegroundHex,
        HighlightHex = HighlightHex,
        HyperlinkUri = HyperlinkUri,
        OriginalRunPropertiesXml = OriginalRunPropertiesXml
    };

    public FlowRun CloneWithText(string text)
    {
        var clone = Clone();
        clone.Text = text;
        return clone;
    }

    public bool HasSameFormatting(FlowRun other) =>
        string.Equals(FontFamily, other.FontFamily, StringComparison.OrdinalIgnoreCase) &&
        NullableEquals(FontSizePt, other.FontSizePt) &&
        IsBold == other.IsBold &&
        IsItalic == other.IsItalic &&
        UnderlineStyle == other.UnderlineStyle &&
        IsStrikethrough == other.IsStrikethrough &&
        IsSuperscript == other.IsSuperscript &&
        IsSubscript == other.IsSubscript &&
        string.Equals(ForegroundHex, other.ForegroundHex, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(HighlightHex, other.HighlightHex, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(HyperlinkUri, other.HyperlinkUri, StringComparison.Ordinal) &&
        string.Equals(OriginalRunPropertiesXml, other.OriginalRunPropertiesXml, StringComparison.Ordinal);

    public bool ContentEquals(FlowRun other) =>
        string.Equals(Text, other.Text, StringComparison.Ordinal) &&
        string.Equals(FontFamily, other.FontFamily, StringComparison.OrdinalIgnoreCase) &&
        NullableEquals(FontSizePt, other.FontSizePt) &&
        IsBold == other.IsBold &&
        IsItalic == other.IsItalic &&
        UnderlineStyle == other.UnderlineStyle &&
        IsStrikethrough == other.IsStrikethrough &&
        IsSuperscript == other.IsSuperscript &&
        IsSubscript == other.IsSubscript &&
        string.Equals(ForegroundHex, other.ForegroundHex, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(HighlightHex, other.HighlightHex, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(HyperlinkUri, other.HyperlinkUri, StringComparison.Ordinal);

    private static bool NullableEquals(double? a, double? b) =>
        (!a.HasValue && !b.HasValue) || (a.HasValue && b.HasValue && Math.Abs(a.Value - b.Value) < 0.05);
}
