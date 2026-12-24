namespace PdfStudio.Core.Documents.Flow;

public sealed class FlowTableCell
{
    public List<FlowParagraphBlock> Paragraphs { get; set; } = [new FlowParagraphBlock()];
    public string? ShadingHex { get; set; }
    public int ColumnSpan { get; set; } = 1;
    public int RowSpan { get; set; } = 1;
    public string? OriginalCellPropertiesXml { get; set; }

    public string Text
    {
        get => Paragraphs.Count == 0 ? string.Empty : string.Join("\n", Paragraphs.Select(p => p.PlainText));
        set
        {
            string[] lines = (value ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (Paragraphs.Count == 0) Paragraphs.Add(new FlowParagraphBlock());
            var templateStyle = Paragraphs[0].StyleId;
            var templateRun = Paragraphs[0].Runs.FirstOrDefault()?.CloneWithText(string.Empty);
            Paragraphs.Clear();
            foreach (string line in lines)
            {
                var p = new FlowParagraphBlock { StyleId = templateStyle, SpaceAfterPt = 2 };
                if (line.Length > 0 || lines.Length == 1)
                {
                    p.Runs.Add((templateRun ?? new FlowRun()).CloneWithText(line));
                }
                Paragraphs.Add(p);
            }
        }
    }

    public FlowTableCell Clone(bool includeBaseline = true) => new()
    {
        ShadingHex = ShadingHex,
        ColumnSpan = ColumnSpan,
        RowSpan = RowSpan,
        OriginalCellPropertiesXml = OriginalCellPropertiesXml,
        Paragraphs = Paragraphs.Select(p => p.CloneParagraph(includeBaseline)).ToList()
    };

    public bool ContentEquals(FlowTableCell? other)
    {
        if (other is null) return false;
        if (!string.Equals(ShadingHex, other.ShadingHex, StringComparison.OrdinalIgnoreCase) ||
            ColumnSpan != other.ColumnSpan ||
            RowSpan != other.RowSpan ||
            Paragraphs.Count != other.Paragraphs.Count)
            return false;
        for (int i = 0; i < Paragraphs.Count; i++)
        {
            if (!Paragraphs[i].ContentEquals(other.Paragraphs[i])) return false;
        }
        return true;
    }
}

public sealed class FlowTableRow
{
    public List<FlowTableCell> Cells { get; set; } = [];
    public double? MinHeightPt { get; set; }

    public FlowTableRow Clone(bool includeBaseline = true) => new()
    {
        MinHeightPt = MinHeightPt,
        Cells = Cells.Select(c => c.Clone(includeBaseline)).ToList()
    };

    public bool ContentEquals(FlowTableRow? other)
    {
        if (other is null || Cells.Count != other.Cells.Count) return false;
        for (int i = 0; i < Cells.Count; i++)
        {
            if (!Cells[i].ContentEquals(other.Cells[i])) return false;
        }
        return true;
    }
}

public sealed class FlowTableBlock : FlowBlock
{
    public List<double> ColumnWidthsPt { get; set; } = [];
    public string? BorderColorHex { get; set; } = "#C6C6C6";
    public List<FlowTableRow> Rows { get; set; } = [];
    public string? OriginalTablePropertiesXml { get; set; }

    public int ColumnCount => Rows.Count == 0 ? ColumnWidthsPt.Count : Rows.Max(r => r.Cells.Count);

    public override string GetPlainText() =>
        string.Join("\n", Rows.Select(r => string.Join("\t", r.Cells.Select(c => c.Text))));

    private int _cachedWordCountRevision = -1;
    private int _cachedTableWordCount;

    public override int WordCount
    {
        get
        {
            if (_cachedWordCountRevision == ContentRevision) return _cachedTableWordCount;
            int count = 0;
            for (int r = 0; r < Rows.Count; r++)
            {
                var cells = Rows[r].Cells;
                for (int c = 0; c < cells.Count; c++)
                {
                    count += FlowTextMetrics.CountWords(cells[c].Text);
                }
            }
            _cachedTableWordCount = count;
            _cachedWordCountRevision = ContentRevision;
            return count;
        }
    }

    public FlowTableCell? GetCell(int row, int col) =>
        row >= 0 && row < Rows.Count && col >= 0 && col < Rows[row].Cells.Count
            ? Rows[row].Cells[col]
            : null;

    public override FlowBlock Clone(bool includeBaseline = true) => CloneTable(includeBaseline);

    public FlowTableBlock CloneTable(bool includeBaseline = true)
    {
        var copy = new FlowTableBlock
        {
            Id = Id,
            SourceBodyElementIndex = SourceBodyElementIndex,
            HasEmbeddedNonTextElements = HasEmbeddedNonTextElements,
            OriginalOpenXml = OriginalOpenXml,
            OriginalTablePropertiesXml = OriginalTablePropertiesXml,
            BorderColorHex = BorderColorHex,
            ColumnWidthsPt = [.. ColumnWidthsPt],
            Rows = Rows.Select(r => r.Clone(includeBaseline)).ToList()
        };
        if (includeBaseline && BaselineSnapshot is not null)
            copy.BaselineSnapshot = BaselineSnapshot.Clone(includeBaseline: false);
        return copy;
    }

    public override bool ContentEquals(FlowBlock? other)
    {
        if (other is not FlowTableBlock t) return false;
        if (Rows.Count != t.Rows.Count ||
            !string.Equals(BorderColorHex, t.BorderColorHex, StringComparison.OrdinalIgnoreCase) ||
            ColumnWidthsPt.Count != t.ColumnWidthsPt.Count)
            return false;
        for (int i = 0; i < ColumnWidthsPt.Count; i++)
        {
            if (Math.Abs(ColumnWidthsPt[i] - t.ColumnWidthsPt[i]) > 0.5) return false;
        }
        for (int i = 0; i < Rows.Count; i++)
        {
            if (!Rows[i].ContentEquals(t.Rows[i])) return false;
        }
        return true;
    }
}

public sealed class FlowImageBlock : FlowBlock
{
    public byte[] ImageBytes { get; set; } = [];
    public string MimeType { get; set; } = "image/png";
    public double WidthPt { get; set; } = 240.0;
    public double HeightPt { get; set; } = 160.0;
    public bool AspectLocked { get; set; } = true;
    public string AltText { get; set; } = string.Empty;
    public FlowTextAlignment Alignment { get; set; } = FlowTextAlignment.Center;
    public string? RelationshipId { get; set; }

    public override string GetPlainText() => string.Empty;
    public override int WordCount => 0;

    public override FlowBlock Clone(bool includeBaseline = true)
    {
        var copy = new FlowImageBlock
        {
            Id = Id,
            SourceBodyElementIndex = SourceBodyElementIndex,
            HasEmbeddedNonTextElements = HasEmbeddedNonTextElements,
            OriginalOpenXml = OriginalOpenXml,
            ImageBytes = ImageBytes,
            MimeType = MimeType,
            WidthPt = WidthPt,
            HeightPt = HeightPt,
            AspectLocked = AspectLocked,
            AltText = AltText,
            Alignment = Alignment,
            RelationshipId = RelationshipId
        };
        if (includeBaseline && BaselineSnapshot is not null)
            copy.BaselineSnapshot = BaselineSnapshot.Clone(includeBaseline: false);
        return copy;
    }

    public override bool ContentEquals(FlowBlock? other) =>
        other is FlowImageBlock img &&
        ReferenceEquals(ImageBytes, img.ImageBytes) &&
        string.Equals(MimeType, img.MimeType, StringComparison.OrdinalIgnoreCase) &&
        Math.Abs(WidthPt - img.WidthPt) < 0.25 &&
        Math.Abs(HeightPt - img.HeightPt) < 0.25 &&
        Alignment == img.Alignment &&
        string.Equals(AltText, img.AltText, StringComparison.Ordinal);
}

public sealed class FlowPageBreakBlock : FlowBlock
{
    public override string GetPlainText() => string.Empty;
    public override int WordCount => 0;

    public override FlowBlock Clone(bool includeBaseline = true)
    {
        var copy = new FlowPageBreakBlock
        {
            Id = Id,
            SourceBodyElementIndex = SourceBodyElementIndex,
            OriginalOpenXml = OriginalOpenXml
        };
        if (includeBaseline && BaselineSnapshot is not null)
            copy.BaselineSnapshot = BaselineSnapshot.Clone(includeBaseline: false);
        return copy;
    }

    public override bool ContentEquals(FlowBlock? other) => other is FlowPageBreakBlock;
}

public sealed class FlowHorizontalRuleBlock : FlowBlock
{
    public string ColorHex { get; set; } = "#C6C6C6";
    public double ThicknessPt { get; set; } = 1.0;

    public override string GetPlainText() => string.Empty;
    public override int WordCount => 0;

    public override FlowBlock Clone(bool includeBaseline = true)
    {
        var copy = new FlowHorizontalRuleBlock
        {
            Id = Id,
            SourceBodyElementIndex = SourceBodyElementIndex,
            OriginalOpenXml = OriginalOpenXml,
            ColorHex = ColorHex,
            ThicknessPt = ThicknessPt
        };
        if (includeBaseline && BaselineSnapshot is not null)
            copy.BaselineSnapshot = BaselineSnapshot.Clone(includeBaseline: false);
        return copy;
    }

    public override bool ContentEquals(FlowBlock? other) =>
        other is FlowHorizontalRuleBlock hr &&
        string.Equals(ColorHex, hr.ColorHex, StringComparison.OrdinalIgnoreCase) &&
        Math.Abs(ThicknessPt - hr.ThicknessPt) < 0.05;
}
