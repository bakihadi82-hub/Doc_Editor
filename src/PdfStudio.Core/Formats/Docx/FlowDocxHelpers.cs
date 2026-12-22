using DocumentFormat.OpenXml.Wordprocessing;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.Core.Formats.Docx;

internal static class FlowDocxHelpers
{
    public static string? NormalizeColorHex(string? val)
    {
        if (string.IsNullOrWhiteSpace(val) || string.Equals(val, "auto", StringComparison.OrdinalIgnoreCase))
            return null;
        string clean = val.Trim().TrimStart('#');
        return clean.Length == 6 ? "#" + clean.ToUpperInvariant() : null;
    }

    public static string StripHash(string? hex) =>
        string.IsNullOrWhiteSpace(hex) ? "000000" : hex.Trim().TrimStart('#').ToUpperInvariant();

    public static string? HighlightValueToHex(HighlightColorValues? value)
    {
        if (value is null || value == HighlightColorValues.None) return null;
        if (value == HighlightColorValues.Yellow) return "#FFF59D";
        if (value == HighlightColorValues.Green) return "#A5D6A7";
        if (value == HighlightColorValues.Cyan) return "#80DEEA";
        if (value == HighlightColorValues.Magenta) return "#F48FB1";
        if (value == HighlightColorValues.Blue) return "#90CAF9";
        if (value == HighlightColorValues.Red) return "#EF9A9A";
        if (value == HighlightColorValues.DarkBlue) return "#1E3A8A";
        if (value == HighlightColorValues.DarkCyan) return "#0F766E";
        if (value == HighlightColorValues.DarkGreen) return "#166534";
        if (value == HighlightColorValues.DarkMagenta) return "#86198F";
        if (value == HighlightColorValues.DarkRed) return "#991B1B";
        if (value == HighlightColorValues.DarkYellow) return "#CA8A04";
        if (value == HighlightColorValues.DarkGray) return "#9CA3AF";
        if (value == HighlightColorValues.LightGray) return "#E5E7EB";
        if (value == HighlightColorValues.Black) return "#111827";
        return null;
    }

    public static HighlightColorValues HexToHighlightValue(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return HighlightColorValues.None;
        return StripHash(hex) switch
        {
            "FFF59D" or "FFFF00" or "FEF08A" or "FACC15" => HighlightColorValues.Yellow,
            "A5D6A7" or "00FF00" or "BBF7D0" => HighlightColorValues.Green,
            "80DEEA" or "00FFFF" or "A5F3FC" => HighlightColorValues.Cyan,
            "F48FB1" or "FF00FF" or "FBCFE8" => HighlightColorValues.Magenta,
            "90CAF9" or "BFDBFE" or "0000FF" => HighlightColorValues.Blue,
            "EF9A9A" or "FECACA" or "FF0000" => HighlightColorValues.Red,
            "E5E7EB" or "D1D5DB" => HighlightColorValues.LightGray,
            "9CA3AF" => HighlightColorValues.DarkGray,
            _ => HighlightColorValues.Yellow
        };
    }

    public static FlowUnderlineStyle ParseUnderline(Underline? u)
    {
        if (u is null) return FlowUnderlineStyle.None;
        var val = u.Val?.Value;
        if (val == UnderlineValues.None) return FlowUnderlineStyle.None;
        if (val == UnderlineValues.Double) return FlowUnderlineStyle.Double;
        if (val == UnderlineValues.Dotted) return FlowUnderlineStyle.Dotted;
        if (val == UnderlineValues.Dash) return FlowUnderlineStyle.Dashed;
        return FlowUnderlineStyle.Single;
    }

    public static UnderlineValues ToOpenXmlUnderline(FlowUnderlineStyle style) => style switch
    {
        FlowUnderlineStyle.Double => UnderlineValues.Double,
        FlowUnderlineStyle.Dotted => UnderlineValues.Dotted,
        FlowUnderlineStyle.Dashed => UnderlineValues.Dash,
        _ => UnderlineValues.Single
    };

    public static FlowTextAlignment ParseAlignment(Justification? j)
    {
        var val = j?.Val?.Value;
        if (val == JustificationValues.Center) return FlowTextAlignment.Center;
        if (val == JustificationValues.Right || val == JustificationValues.End) return FlowTextAlignment.Right;
        if (val == JustificationValues.Both || val == JustificationValues.Distribute) return FlowTextAlignment.Justify;
        return FlowTextAlignment.Left;
    }

    public static JustificationValues ToOpenXmlAlignment(FlowTextAlignment align) => align switch
    {
        FlowTextAlignment.Center => JustificationValues.Center,
        FlowTextAlignment.Right => JustificationValues.Right,
        FlowTextAlignment.Justify => JustificationValues.Both,
        _ => JustificationValues.Left
    };

    public static string MimeTypeToExtension(string? mime) => mime?.ToLowerInvariant() switch
    {
        "image/jpeg" or "image/jpg" => ".jpg",
        "image/bmp" => ".bmp",
        "image/gif" => ".gif",
        "image/webp" => ".webp",
        _ => ".png"
    };
}
