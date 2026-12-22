namespace PdfStudio.Core.Documents.Flow;

/// <summary>
/// Complete rich flow document DOM supporting full word-processing fidelity and lossless OpenXML round-tripping.
/// </summary>
public sealed class FlowDocument
{
    public FlowPageSettings PageSettings { get; set; } = new();
    public FlowPageSettings? BaselinePageSettings { get; set; }
    public FlowStyleSheet StyleSheet { get; set; } = FlowStyleSheet.CreateDefault();
    public List<FlowBlock> Blocks { get; } = [];
    public byte[]? OriginalPackageBytes { get; set; }
    public bool HasUnsupportedElements { get; set; }
    public string? UnsupportedElementsWarning { get; set; }

    public int WordCount => Blocks.Sum(b => b.WordCount);

    public int CharacterCount => Blocks.Sum(b => b.GetPlainText().Length);

    public int CharacterCountNoSpaces => Blocks.Sum(b =>
    {
        int n = 0;
        foreach (char c in b.GetPlainText())
        {
            if (!char.IsWhiteSpace(c)) n++;
        }
        return n;
    });

    public int ParagraphCount => Blocks.Count(b => b is FlowParagraphBlock);

    public bool ArePageSettingsModified =>
        BaselinePageSettings is null || !PageSettings.ContentEquals(BaselinePageSettings);

    public FlowDocument Clone(bool includeBaselines = true)
    {
        var copy = new FlowDocument
        {
            PageSettings = PageSettings.Clone(),
            BaselinePageSettings = includeBaselines ? BaselinePageSettings?.Clone() : null,
            StyleSheet = StyleSheet.Clone(),
            OriginalPackageBytes = OriginalPackageBytes,
            HasUnsupportedElements = HasUnsupportedElements,
            UnsupportedElementsWarning = UnsupportedElementsWarning
        };
        foreach (var block in Blocks)
        {
            copy.Blocks.Add(block.Clone(includeBaselines));
        }
        return copy;
    }

    public void SyncBaselinesFrom(FlowDocument saved)
    {
        OriginalPackageBytes = saved.OriginalPackageBytes;
        BaselinePageSettings = saved.PageSettings.Clone();
        for (int i = 0; i < Blocks.Count && i < saved.Blocks.Count; i++)
        {
            Blocks[i].SourceBodyElementIndex = saved.Blocks[i].SourceBodyElementIndex;
            Blocks[i].BaselineSnapshot = saved.Blocks[i].Clone(includeBaseline: false);
            if (Blocks[i] is FlowImageBlock localImg && saved.Blocks[i] is FlowImageBlock savedImg)
            {
                localImg.RelationshipId = savedImg.RelationshipId;
            }
        }
    }

    public static FlowDocument CreateBlank(string defaultFont = "Calibri")
    {
        var doc = new FlowDocument();
        doc.StyleSheet.Resolve(FlowStyleIds.Normal).FontFamily = defaultFont;
        doc.Blocks.Add(new FlowParagraphBlock { StyleId = FlowStyleIds.Normal });
        return doc;
    }
}
