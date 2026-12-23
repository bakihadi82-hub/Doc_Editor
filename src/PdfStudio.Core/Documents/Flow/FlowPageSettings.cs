namespace PdfStudio.Core.Documents.Flow;

public enum PaperSizePreset
{
    Letter,
    A4,
    Legal,
    Custom
}

public enum PageOrientation
{
    Portrait,
    Landscape
}

public enum PageMarginPreset
{
    Normal,
    Narrow,
    Wide,
    Custom
}

/// <summary>
/// Physical page geometry, margins (in points), header/footer text, and raw OpenXML section properties.
/// </summary>
public sealed class FlowPageSettings
{
    public PaperSizePreset PaperSize { get; set; } = PaperSizePreset.Letter;
    public PageOrientation Orientation { get; set; } = PageOrientation.Portrait;
    public double CustomWidthPt { get; set; } = 612.0;
    public double CustomHeightPt { get; set; } = 792.0;
    public double MarginTopPt { get; set; } = 72.0;
    public double MarginBottomPt { get; set; } = 72.0;
    public double MarginLeftPt { get; set; } = 72.0;
    public double MarginRightPt { get; set; } = 72.0;
    public double HeaderMarginPt { get; set; } = 36.0;
    public double FooterMarginPt { get; set; } = 36.0;
    public string HeaderText { get; set; } = string.Empty;
    public string FooterText { get; set; } = string.Empty;
    public bool ShowPageNumbers { get; set; } = true;
    public string? OriginalSectionPropertiesXml { get; set; }

    public double BaseWidthPt => PaperSize switch
    {
        PaperSizePreset.A4 => 595.28,
        PaperSizePreset.Legal => 612.0,
        PaperSizePreset.Custom => Math.Max(144.0, CustomWidthPt),
        _ => 612.0
    };

    public double BaseHeightPt => PaperSize switch
    {
        PaperSizePreset.A4 => 841.89,
        PaperSizePreset.Legal => 1008.0,
        PaperSizePreset.Custom => Math.Max(144.0, CustomHeightPt),
        _ => 792.0
    };

    public double PageWidthPt => Orientation == PageOrientation.Landscape
        ? Math.Max(BaseWidthPt, BaseHeightPt)
        : Math.Min(BaseWidthPt, BaseHeightPt);

    public double PageHeightPt => Orientation == PageOrientation.Landscape
        ? Math.Min(BaseWidthPt, BaseHeightPt)
        : Math.Max(BaseWidthPt, BaseHeightPt);

    public double ContentWidthPt => Math.Max(72.0, PageWidthPt - MarginLeftPt - MarginRightPt);
    public double ContentHeightPt => Math.Max(72.0, PageHeightPt - MarginTopPt - MarginBottomPt);

    public PageMarginPreset MarginPreset
    {
        get
        {
            if (Near(MarginTopPt, 72) && Near(MarginBottomPt, 72) && Near(MarginLeftPt, 72) && Near(MarginRightPt, 72))
                return PageMarginPreset.Normal;
            if (Near(MarginTopPt, 36) && Near(MarginBottomPt, 36) && Near(MarginLeftPt, 36) && Near(MarginRightPt, 36))
                return PageMarginPreset.Narrow;
            if (Near(MarginTopPt, 72) && Near(MarginBottomPt, 72) && Near(MarginLeftPt, 108) && Near(MarginRightPt, 108))
                return PageMarginPreset.Wide;
            return PageMarginPreset.Custom;
        }
    }

    public void ApplyMarginPreset(PageMarginPreset preset)
    {
        switch (preset)
        {
            case PageMarginPreset.Narrow:
                MarginTopPt = MarginBottomPt = MarginLeftPt = MarginRightPt = 36.0;
                break;
            case PageMarginPreset.Wide:
                MarginTopPt = MarginBottomPt = 72.0;
                MarginLeftPt = MarginRightPt = 108.0;
                break;
            case PageMarginPreset.Normal:
                MarginTopPt = MarginBottomPt = MarginLeftPt = MarginRightPt = 72.0;
                break;
        }
    }

    public void ApplyPaperSize(PaperSizePreset preset)
    {
        PaperSize = preset;
        if (preset == PaperSizePreset.Letter) { CustomWidthPt = 612.0; CustomHeightPt = 792.0; }
        else if (preset == PaperSizePreset.A4) { CustomWidthPt = 595.28; CustomHeightPt = 841.89; }
        else if (preset == PaperSizePreset.Legal) { CustomWidthPt = 612.0; CustomHeightPt = 1008.0; }
    }

    public FlowPageSettings Clone() => new()
    {
        PaperSize = PaperSize,
        Orientation = Orientation,
        CustomWidthPt = CustomWidthPt,
        CustomHeightPt = CustomHeightPt,
        MarginTopPt = MarginTopPt,
        MarginBottomPt = MarginBottomPt,
        MarginLeftPt = MarginLeftPt,
        MarginRightPt = MarginRightPt,
        HeaderMarginPt = HeaderMarginPt,
        FooterMarginPt = FooterMarginPt,
        HeaderText = HeaderText,
        FooterText = FooterText,
        ShowPageNumbers = ShowPageNumbers,
        OriginalSectionPropertiesXml = OriginalSectionPropertiesXml
    };

    public bool ContentEquals(FlowPageSettings? other) =>
        other is not null &&
        PaperSize == other.PaperSize &&
        Orientation == other.Orientation &&
        Near(PageWidthPt, other.PageWidthPt) &&
        Near(PageHeightPt, other.PageHeightPt) &&
        Near(MarginTopPt, other.MarginTopPt) &&
        Near(MarginBottomPt, other.MarginBottomPt) &&
        Near(MarginLeftPt, other.MarginLeftPt) &&
        Near(MarginRightPt, other.MarginRightPt) &&
        Near(HeaderMarginPt, other.HeaderMarginPt) &&
        Near(FooterMarginPt, other.FooterMarginPt) &&
        string.Equals(HeaderText, other.HeaderText, StringComparison.Ordinal) &&
        string.Equals(FooterText, other.FooterText, StringComparison.Ordinal) &&
        ShowPageNumbers == other.ShowPageNumbers;

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.25;
}
