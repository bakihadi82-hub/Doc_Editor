namespace PdfStudio.Core.Formats.Pptx;

public sealed class PptxTextRun
{
    public string Text { get; set; } = string.Empty;
    public string FontFamily { get; set; } = "Calibri";
    public double FontSizePt { get; set; } = 18.0;
    public bool IsBold { get; set; }
    public bool IsItalic { get; set; }
    public string ColorHex { get; set; } = "#1F1F1F";
}

public sealed class PptxTextParagraph
{
    public string Alignment { get; set; } = "Left";
    public bool IsBullet { get; set; }
    public List<PptxTextRun> Runs { get; } = [];
    public string PlainText => string.Concat(Runs.Select(r => r.Text));
}

public enum PptxElementKind
{
    Shape,
    Image,
    Table
}

public sealed class PptxSlideElement
{
    public PptxElementKind Kind { get; set; } = PptxElementKind.Shape;
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public string? FillHex { get; set; }
    public string? StrokeHex { get; set; }
    public double StrokeWidthPx { get; set; }
    public List<PptxTextParagraph> Paragraphs { get; } = [];
    public byte[]? ImageBytes { get; set; }
    public List<List<string>> TableRows { get; } = [];
}

public sealed class PptxSlideData
{
    public int SlideNumber { get; set; } = 1;
    public string Title { get; set; } = string.Empty;
    public string BackgroundHex { get; set; } = "#FFFFFF";
    public byte[]? BackgroundImageBytes { get; set; }
    public string SpeakerNotes { get; set; } = string.Empty;
    public List<PptxSlideElement> Elements { get; } = [];

    public string ExtractAllText()
    {
        var parts = new List<string>();
        foreach (var el in Elements)
        {
            foreach (var p in el.Paragraphs)
            {
                string t = p.PlainText;
                if (!string.IsNullOrWhiteSpace(t)) parts.Add(t);
            }
            foreach (var row in el.TableRows)
            {
                string rt = string.Join(" ", row.Where(c => !string.IsNullOrWhiteSpace(c)));
                if (!string.IsNullOrWhiteSpace(rt)) parts.Add(rt);
            }
        }
        if (!string.IsNullOrWhiteSpace(SpeakerNotes)) parts.Add(SpeakerNotes);
        return string.Join("\n", parts);
    }
}

public sealed class PptxPresentationData
{
    public double SlideWidthPx { get; set; } = 960.0;
    public double SlideHeightPx { get; set; } = 540.0;
    public List<PptxSlideData> Slides { get; } = [];
}
