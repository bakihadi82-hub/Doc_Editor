namespace PdfStudio.Core.Documents.Flow;

public static class FlowStyleIds
{
    public const string Normal = "Normal";
    public const string Heading1 = "Heading1";
    public const string Heading2 = "Heading2";
    public const string Heading3 = "Heading3";
    public const string Heading4 = "Heading4";
    public const string Heading5 = "Heading5";
    public const string Heading6 = "Heading6";
    public const string Title = "Title";
    public const string Subtitle = "Subtitle";
    public const string Quote = "Quote";
    public const string Code = "Code";

    public static string Normalize(string? styleId)
    {
        if (string.IsNullOrWhiteSpace(styleId)) return Normal;
        return styleId.Trim().Replace(" ", string.Empty).ToLowerInvariant() switch
        {
            "heading1" or "h1" => Heading1,
            "heading2" or "h2" => Heading2,
            "heading3" or "h3" => Heading3,
            "heading4" or "h4" => Heading4,
            "heading5" or "h5" => Heading5,
            "heading6" or "h6" => Heading6,
            "title" => Title,
            "subtitle" => Subtitle,
            "quote" or "intensequote" or "blockquote" => Quote,
            "code" or "preformatted" => Code,
            _ => Normal
        };
    }

    public static bool IsHeading(string? styleId) => Normalize(styleId) is
        Heading1 or Heading2 or Heading3 or Heading4 or Heading5 or Heading6 or Title;

    public static int? HeadingLevel(string? styleId) => Normalize(styleId) switch
    {
        Title or Heading1 => 0,
        Heading2 => 1,
        Heading3 => 2,
        Heading4 => 3,
        Heading5 => 4,
        Heading6 => 5,
        _ => null
    };
}

public sealed class FlowParagraphStyle
{
    public string StyleId { get; set; } = FlowStyleIds.Normal;
    public string DisplayName { get; set; } = "Normal";
    public string FontFamily { get; set; } = "Calibri";
    public double FontSizePt { get; set; } = 11.0;
    public bool IsBold { get; set; }
    public bool IsItalic { get; set; }
    public string ForegroundHex { get; set; } = "#1F1F1F";
    public double SpaceBeforePt { get; set; }
    public double SpaceAfterPt { get; set; } = 6.0;
    public double LineSpacing { get; set; } = 1.15;
    public double LeftIndentPt { get; set; }
    public string? ShadingHex { get; set; }
    public string? BorderLeftHex { get; set; }
    public bool KeepWithNext { get; set; }
    public int? OutlineLevel { get; set; }

    public FlowParagraphStyle Clone() => new()
    {
        StyleId = StyleId,
        DisplayName = DisplayName,
        FontFamily = FontFamily,
        FontSizePt = FontSizePt,
        IsBold = IsBold,
        IsItalic = IsItalic,
        ForegroundHex = ForegroundHex,
        SpaceBeforePt = SpaceBeforePt,
        SpaceAfterPt = SpaceAfterPt,
        LineSpacing = LineSpacing,
        LeftIndentPt = LeftIndentPt,
        ShadingHex = ShadingHex,
        BorderLeftHex = BorderLeftHex,
        KeepWithNext = KeepWithNext,
        OutlineLevel = OutlineLevel
    };
}

public sealed class FlowStyleSheet
{
    public Dictionary<string, FlowParagraphStyle> Styles { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static FlowStyleSheet CreateDefault()
    {
        var sheet = new FlowStyleSheet();
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Normal, DisplayName = "Normal", FontFamily = "Calibri", FontSizePt = 11, SpaceAfterPt = 6, LineSpacing = 1.15 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Heading1, DisplayName = "Heading 1", FontFamily = "Calibri", FontSizePt = 16, IsBold = true, ForegroundHex = "#185ABD", SpaceBeforePt = 12, SpaceAfterPt = 4, LineSpacing = 1.15, KeepWithNext = true, OutlineLevel = 0 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Heading2, DisplayName = "Heading 2", FontFamily = "Calibri", FontSizePt = 13, IsBold = true, ForegroundHex = "#185ABD", SpaceBeforePt = 10, SpaceAfterPt = 3, LineSpacing = 1.15, KeepWithNext = true, OutlineLevel = 1 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Heading3, DisplayName = "Heading 3", FontFamily = "Calibri", FontSizePt = 12, IsBold = true, ForegroundHex = "#1F4E79", SpaceBeforePt = 8, SpaceAfterPt = 2, LineSpacing = 1.15, KeepWithNext = true, OutlineLevel = 2 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Heading4, DisplayName = "Heading 4", FontFamily = "Calibri", FontSizePt = 11, IsBold = true, IsItalic = true, ForegroundHex = "#1F4E79", SpaceBeforePt = 6, SpaceAfterPt = 2, LineSpacing = 1.15, KeepWithNext = true, OutlineLevel = 3 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Heading5, DisplayName = "Heading 5", FontFamily = "Calibri", FontSizePt = 10.5, IsBold = true, ForegroundHex = "#4A5568", SpaceBeforePt = 5, SpaceAfterPt = 2, LineSpacing = 1.15, KeepWithNext = true, OutlineLevel = 4 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Heading6, DisplayName = "Heading 6", FontFamily = "Calibri", FontSizePt = 10, IsBold = true, IsItalic = true, ForegroundHex = "#5C5C5C", SpaceBeforePt = 4, SpaceAfterPt = 2, LineSpacing = 1.15, KeepWithNext = true, OutlineLevel = 5 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Title, DisplayName = "Title", FontFamily = "Calibri", FontSizePt = 24, IsBold = true, ForegroundHex = "#1F1F1F", SpaceBeforePt = 0, SpaceAfterPt = 6, LineSpacing = 1.1, KeepWithNext = true, OutlineLevel = 0 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Subtitle, DisplayName = "Subtitle", FontFamily = "Calibri", FontSizePt = 13, IsItalic = true, ForegroundHex = "#5C5C5C", SpaceBeforePt = 0, SpaceAfterPt = 8, LineSpacing = 1.15 });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Quote, DisplayName = "Quote", FontFamily = "Calibri", FontSizePt = 11, IsItalic = true, ForegroundHex = "#4A5568", SpaceBeforePt = 6, SpaceAfterPt = 6, LineSpacing = 1.2, LeftIndentPt = 18, BorderLeftHex = "#185ABD" });
        sheet.Add(new FlowParagraphStyle { StyleId = FlowStyleIds.Code, DisplayName = "Code", FontFamily = "Cascadia Mono", FontSizePt = 10, ForegroundHex = "#1F1F1F", SpaceBeforePt = 4, SpaceAfterPt = 4, LineSpacing = 1.2, LeftIndentPt = 8, ShadingHex = "#F3F4F6" });
        return sheet;
    }

    public void Add(FlowParagraphStyle style) => Styles[style.StyleId] = style;

    public FlowParagraphStyle Resolve(string? styleId)
    {
        string normalized = FlowStyleIds.Normalize(styleId);
        if (Styles.TryGetValue(normalized, out var style)) return style;
        return Styles.TryGetValue(FlowStyleIds.Normal, out var normal)
            ? normal
            : new FlowParagraphStyle();
    }

    public FlowStyleSheet Clone()
    {
        var copy = new FlowStyleSheet();
        foreach (var (k, v) in Styles) copy.Styles[k] = v.Clone();
        return copy;
    }
}
