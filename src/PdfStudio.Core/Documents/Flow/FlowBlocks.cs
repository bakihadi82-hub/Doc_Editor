namespace PdfStudio.Core.Documents.Flow;

public enum FlowTextAlignment
{
    Left,
    Center,
    Right,
    Justify
}

public enum FlowListKind
{
    None,
    Bullet,
    Numbered
}

public abstract class FlowBlock
{
    private static int _nextRevision;
    private int _cachedWordCount = -1;

    public Guid Id { get; init; } = Guid.NewGuid();
    public int ContentRevision { get; private set; } = Interlocked.Increment(ref _nextRevision);
    public int? SourceBodyElementIndex { get; set; }
    public bool HasEmbeddedNonTextElements { get; set; }
    public string? OriginalOpenXml { get; set; }
    public FlowBlock? BaselineSnapshot { get; set; }

    public void BumpRevision()
    {
        ContentRevision = Interlocked.Increment(ref _nextRevision);
        _cachedWordCount = -1;
    }

    public abstract FlowBlock Clone(bool includeBaseline = true);
    public abstract bool ContentEquals(FlowBlock? other);
    public abstract string GetPlainText();
    public virtual int WordCount
    {
        get
        {
            int cached = _cachedWordCount;
            if (cached >= 0) return cached;
            cached = FlowTextMetrics.CountWords(GetPlainText());
            _cachedWordCount = cached;
            return cached;
        }
    }
}

public sealed class FlowParagraphBlock : FlowBlock
{
    public string StyleId { get; set; } = FlowStyleIds.Normal;
    public FlowTextAlignment Alignment { get; set; } = FlowTextAlignment.Left;
    public double LineSpacing { get; set; } = 1.15;
    public double SpaceBeforePt { get; set; }
    public double SpaceAfterPt { get; set; } = 6.0;
    public double LeftIndentPt { get; set; }
    public double RightIndentPt { get; set; }
    public double FirstLineIndentPt { get; set; }
    public FlowListKind ListKind { get; set; } = FlowListKind.None;
    public int ListLevel { get; set; }
    public string? ShadingHex { get; set; }
    public string? BorderBottomHex { get; set; }
    public bool KeepWithNext { get; set; }
    public List<FlowRun> Runs { get; set; } = [];
    public string? OriginalParagraphPropertiesXml { get; set; }

    public string PlainText
    {
        get => Runs.Count == 0 ? string.Empty : string.Concat(Runs.Select(r => r.Text));
        set => ReplaceTextDiff(value ?? string.Empty);
    }

    public override string GetPlainText() => PlainText;

    public FlowRun GetRunAtOffset(int offset)
    {
        if (Runs.Count == 0) return new FlowRun();
        int clamped = Math.Clamp(offset, 0, PlainText.Length);
        int pos = 0;
        for (int i = 0; i < Runs.Count; i++)
        {
            int end = pos + Runs[i].Text.Length;
            if (clamped <= end || i == Runs.Count - 1)
            {
                if (clamped == end && i + 1 < Runs.Count && Runs[i].Text.Length == 0)
                {
                    pos = end;
                    continue;
                }
                return Runs[i];
            }
            pos = end;
        }
        return Runs[^1];
    }

    public void InsertText(int offset, string text, FlowRun? templateRun = null)
    {
        if (string.IsNullOrEmpty(text)) return;
        int len = PlainText.Length;
        int clamped = Math.Clamp(offset, 0, len);

        if (Runs.Count == 0)
        {
            var run = (templateRun ?? new FlowRun()).CloneWithText(text);
            Runs.Add(run);
            BumpRevision();
            return;
        }

        int pos = 0;
        for (int i = 0; i < Runs.Count; i++)
        {
            var run = Runs[i];
            int rEnd = pos + run.Text.Length;
            if (clamped <= rEnd || i == Runs.Count - 1)
            {
                int local = Math.Clamp(clamped - pos, 0, run.Text.Length);
                if (templateRun is not null && !templateRun.HasSameFormatting(run))
                {
                    var left = local > 0 ? run.CloneWithText(run.Text[..local]) : null;
                    var mid = templateRun.CloneWithText(text);
                    var right = local < run.Text.Length ? run.CloneWithText(run.Text[local..]) : null;
                    Runs.RemoveAt(i);
                    int ins = i;
                    if (left is not null) Runs.Insert(ins++, left);
                    Runs.Insert(ins++, mid);
                    if (right is not null) Runs.Insert(ins, right);
                }
                else
                {
                    run.Text = run.Text.Insert(local, text);
                }
                MergeAdjacentRuns();
                return;
            }
            pos = rEnd;
        }
    }

    public void DeleteRange(int start, int length)
    {
        if (length <= 0 || Runs.Count == 0) return;
        int fullLen = PlainText.Length;
        int a = Math.Clamp(start, 0, fullLen);
        int b = Math.Clamp(start + length, a, fullLen);
        if (b <= a) return;

        var fallback = GetRunAtOffset(a).CloneWithText(string.Empty);
        var kept = new List<FlowRun>(Runs.Count);
        int pos = 0;
        foreach (var run in Runs)
        {
            int rStart = pos;
            int rEnd = pos + run.Text.Length;
            pos = rEnd;

            if (rEnd <= a || rStart >= b)
            {
                kept.Add(run);
                continue;
            }

            string left = a > rStart ? run.Text[..(a - rStart)] : string.Empty;
            string right = b < rEnd ? run.Text[(b - rStart)..] : string.Empty;
            if (left.Length + right.Length > 0)
            {
                kept.Add(run.CloneWithText(left + right));
            }
        }

        Runs = kept.Count > 0 ? MergeAdjacent(kept) : [fallback];
        BumpRevision();
    }

    public List<FlowRun> ExtractRuns(int start, int length)
    {
        var result = new List<FlowRun>();
        if (length <= 0 || Runs.Count == 0) return result;
        int a = Math.Clamp(start, 0, PlainText.Length);
        int b = Math.Clamp(start + length, a, PlainText.Length);
        if (b <= a) return result;

        int pos = 0;
        foreach (var run in Runs)
        {
            int rStart = pos;
            int rEnd = pos + run.Text.Length;
            pos = rEnd;
            if (rEnd <= a || rStart >= b || run.Text.Length == 0) continue;
            int ca = Math.Max(a, rStart) - rStart;
            int cb = Math.Min(b, rEnd) - rStart;
            if (cb > ca) result.Add(run.CloneWithText(run.Text[ca..cb]));
        }
        return MergeAdjacent(result);
    }

    public void ApplyFormat(int start, int length, Action<FlowRun> mutator)
    {
        string full = PlainText;
        if (Runs.Count == 0)
        {
            var r = new FlowRun();
            mutator(r);
            Runs.Add(r);
            BumpRevision();
            return;
        }

        int a = Math.Clamp(start, 0, full.Length);
        int b = Math.Clamp(start + Math.Max(0, length), a, full.Length);
        if (b <= a)
        {
            foreach (var r in Runs) mutator(r);
            MergeAdjacentRuns();
            return;
        }

        var split = new List<FlowRun>(Runs.Count + 2);
        int pos = 0;
        foreach (var run in Runs)
        {
            int rStart = pos;
            int rEnd = pos + run.Text.Length;
            pos = rEnd;
            if (run.Text.Length == 0) continue;

            if (rEnd <= a || rStart >= b)
            {
                split.Add(run.Clone());
                continue;
            }

            int ca = Math.Max(a, rStart) - rStart;
            int cb = Math.Min(b, rEnd) - rStart;
            if (ca > 0) split.Add(run.CloneWithText(run.Text[..ca]));
            var mid = run.CloneWithText(run.Text[ca..cb]);
            mutator(mid);
            split.Add(mid);
            if (cb < run.Text.Length) split.Add(run.CloneWithText(run.Text[cb..]));
        }

        Runs = split.Count > 0 ? MergeAdjacent(split) : Runs;
        BumpRevision();
    }

    public void MergeAdjacentRuns()
    {
        Runs = MergeAdjacent(Runs);
        BumpRevision();
    }

    private void ReplaceTextDiff(string next)
    {
        string oldText = PlainText;
        if (string.Equals(oldText, next, StringComparison.Ordinal)) return;
        if (Runs.Count == 0)
        {
            if (next.Length > 0) Runs.Add(new FlowRun { Text = next });
            BumpRevision();
            return;
        }
        if (Runs.Count == 1)
        {
            Runs[0].Text = next;
            BumpRevision();
            return;
        }
        if (next.Length == 0)
        {
            var anchor = Runs[0].CloneWithText(string.Empty);
            Runs.Clear();
            Runs.Add(anchor);
            BumpRevision();
            return;
        }

        int minLen = Math.Min(oldText.Length, next.Length);
        int prefix = 0;
        while (prefix < minLen && oldText[prefix] == next[prefix]) prefix++;
        int suffix = 0;
        while (suffix < minLen - prefix && oldText[oldText.Length - 1 - suffix] == next[next.Length - 1 - suffix]) suffix++;

        int deleteLen = oldText.Length - prefix - suffix;
        string inserted = next.Substring(prefix, next.Length - prefix - suffix);
        var template = GetRunAtOffset(prefix).CloneWithText(string.Empty);
        if (deleteLen > 0) DeleteRange(prefix, deleteLen);
        if (inserted.Length > 0) InsertText(prefix, inserted, template);
    }

    private static List<FlowRun> MergeAdjacent(List<FlowRun> runs)
    {
        if (runs.Count <= 1) return runs;
        var merged = new List<FlowRun>(runs.Count);
        foreach (var r in runs)
        {
            if (r.Text.Length == 0 && runs.Any(x => x.Text.Length > 0)) continue;
            if (merged.Count > 0 && merged[^1].HasSameFormatting(r))
            {
                merged[^1].Text += r.Text;
                continue;
            }
            merged.Add(r);
        }
        return merged;
    }

    public override FlowBlock Clone(bool includeBaseline = true) => CloneParagraph(includeBaseline);

    public FlowParagraphBlock CloneParagraph(bool includeBaseline = true)
    {
        var copy = new FlowParagraphBlock
        {
            Id = Id,
            SourceBodyElementIndex = SourceBodyElementIndex,
            HasEmbeddedNonTextElements = HasEmbeddedNonTextElements,
            OriginalOpenXml = OriginalOpenXml,
            OriginalParagraphPropertiesXml = OriginalParagraphPropertiesXml,
            StyleId = StyleId,
            Alignment = Alignment,
            LineSpacing = LineSpacing,
            SpaceBeforePt = SpaceBeforePt,
            SpaceAfterPt = SpaceAfterPt,
            LeftIndentPt = LeftIndentPt,
            RightIndentPt = RightIndentPt,
            FirstLineIndentPt = FirstLineIndentPt,
            ListKind = ListKind,
            ListLevel = ListLevel,
            ShadingHex = ShadingHex,
            BorderBottomHex = BorderBottomHex,
            KeepWithNext = KeepWithNext,
            Runs = Runs.Select(r => r.Clone()).ToList()
        };
        if (includeBaseline && BaselineSnapshot is not null)
            copy.BaselineSnapshot = BaselineSnapshot.Clone(includeBaseline: false);
        return copy;
    }

    public override bool ContentEquals(FlowBlock? other)
    {
        if (other is not FlowParagraphBlock p) return false;
        if (!string.Equals(StyleId, p.StyleId, StringComparison.OrdinalIgnoreCase) ||
            Alignment != p.Alignment ||
            Math.Abs(LineSpacing - p.LineSpacing) > 0.01 ||
            Math.Abs(SpaceBeforePt - p.SpaceBeforePt) > 0.1 ||
            Math.Abs(SpaceAfterPt - p.SpaceAfterPt) > 0.1 ||
            Math.Abs(LeftIndentPt - p.LeftIndentPt) > 0.1 ||
            Math.Abs(RightIndentPt - p.RightIndentPt) > 0.1 ||
            Math.Abs(FirstLineIndentPt - p.FirstLineIndentPt) > 0.1 ||
            ListKind != p.ListKind ||
            ListLevel != p.ListLevel ||
            !string.Equals(ShadingHex, p.ShadingHex, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(BorderBottomHex, p.BorderBottomHex, StringComparison.OrdinalIgnoreCase) ||
            KeepWithNext != p.KeepWithNext ||
            Runs.Count != p.Runs.Count)
        {
            return false;
        }
        for (int i = 0; i < Runs.Count; i++)
        {
            if (!Runs[i].ContentEquals(p.Runs[i])) return false;
        }
        return true;
    }
}

public static class FlowTextMetrics
{
    public static int CountWords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        int count = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord) { inWord = true; count++; }
        }
        return count;
    }
}
