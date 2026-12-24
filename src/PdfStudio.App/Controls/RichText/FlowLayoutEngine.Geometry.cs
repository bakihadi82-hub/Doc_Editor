using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.Controls.RichText;

public static partial class FlowLayoutEngine
{
    public static FlowPosition HitTestPoint(FlowLayoutDocument layout, Point pt)
    {
        if (layout.AllBlocks.Count == 0) return new FlowPosition(0, 0);

        // Fast-select page matching pt.Y (or nearest page) to avoid scanning off-screen pages.
        LaidOutPage? targetPage = null;
        if (layout.Pages.Count > 0)
        {
            double bestPageDist = double.MaxValue;
            foreach (var pg in layout.Pages)
            {
                double dy = pt.Y < pg.SheetRect.Top ? pg.SheetRect.Top - pt.Y : pt.Y > pg.SheetRect.Bottom ? pt.Y - pg.SheetRect.Bottom : 0;
                if (dy == 0) { targetPage = pg; break; }
                if (dy < bestPageDist) { bestPageDist = dy; targetPage = pg; }
            }
        }

        IReadOnlyList<LaidOutBlock> candidates = targetPage is { Blocks.Count: > 0 } ? targetPage.Blocks : layout.AllBlocks;

        foreach (var b in candidates)
        {
            if (b.TableCells.Count == 0) continue;
            foreach (var cell in b.TableCells)
            {
                if (cell.Bounds.Contains(pt))
                {
                    int off = HitTestLayoutSlice(cell.Layout, new Point(pt.X - cell.TextBounds.X, pt.Y - cell.TextBounds.Y), cell.Text.Length, 0, -1);
                    return new FlowPosition(b.BlockIndex, off, cell.Row, cell.Col);
                }
            }
        }

        // Check tables spanning across pages if not found on targetPage.
        if (targetPage is not null)
        {
            foreach (var b in layout.AllBlocks)
            {
                if (b.TableCells.Count == 0 || b.PageIndex == targetPage.PageIndex) continue;
                if (b.Bounds.Top > pt.Y || b.Bounds.Bottom < pt.Y) continue;
                foreach (var cell in b.TableCells)
                {
                    if (cell.Bounds.Contains(pt))
                    {
                        int off = HitTestLayoutSlice(cell.Layout, new Point(pt.X - cell.TextBounds.X, pt.Y - cell.TextBounds.Y), cell.Text.Length, 0, -1);
                        return new FlowPosition(b.BlockIndex, off, cell.Row, cell.Col);
                    }
                }
            }
        }

        LaidOutBlock? nearest = null;
        double bestDist = double.MaxValue;
        foreach (var b in candidates)
        {
            double dy = pt.Y < b.Bounds.Top ? b.Bounds.Top - pt.Y : pt.Y > b.Bounds.Bottom ? pt.Y - b.Bounds.Bottom : 0;
            if (dy == 0) { nearest = b; break; }
            if (dy < bestDist) { bestDist = dy; nearest = b; }
        }

        if (nearest is null) return new FlowPosition(0, 0);
        if (nearest.TextLayout is not null && nearest.Block is FlowParagraphBlock p)
        {
            int off = HitTestLayoutSlice(
                nearest.TextLayout,
                new Point(pt.X - nearest.TextBounds.X, pt.Y - nearest.TextBounds.Y),
                p.PlainText.Length,
                nearest.SliceStartLine,
                nearest.SliceEndLine);
            return new FlowPosition(nearest.BlockIndex, off);
        }
        return new FlowPosition(nearest.BlockIndex, 0);
    }

    public static int HitTestLayout(TextLayout tl, Point local, int maxLen) =>
        HitTestLayoutSlice(tl, local, maxLen, 0, -1);

    private static int HitTestLayoutSlice(TextLayout tl, Point local, int maxLen, int sliceStart, int sliceEnd)
    {
        var (start, end) = ResolveSliceRange(tl, sliceStart, sliceEnd);
        if (end <= start) return 0;

        double y = 0;
        TextLine targetLine = tl.TextLines[end - 1];
        for (int li = start; li < end; li++)
        {
            var line = tl.TextLines[li];
            if (local.Y <= y + line.Height) { targetLine = line; break; }
            y += line.Height;
        }
        var hit = targetLine.GetCharacterHitFromDistance(Math.Max(0, local.X));
        int pos = hit.FirstCharacterIndex + hit.TrailingLength;
        return Math.Clamp(pos, 0, Math.Max(0, maxLen));
    }

    public static Rect GetCaretRect(FlowLayoutDocument layout, FlowPosition pos)
    {
        var slices = layout.GetBlockSlices(pos.BlockIndex);
        if (slices.Count == 0) return default;

        if (pos.IsInTable)
        {
            var cell = slices[0].TableCells.FirstOrDefault(c => c.Row == pos.TableRow && c.Col == pos.TableCol);
            if (cell is null) return default;
            var ch = GetPositionRect(cell.Layout, pos.CharOffset, cell.TextBounds.TopLeft);
            return new Rect(ch.X, ch.Y, 1.5, Math.Max(14, ch.Height));
        }

        if (slices[0].TextLayout is null)
            return new Rect(slices[0].Bounds.X, slices[0].Bounds.Y, 1.5, Math.Max(14, slices[0].Bounds.Height));

        for (int i = 0; i < slices.Count; i++)
        {
            var b = slices[i];
            if (b.TextLayout is null) continue;
            var (s, e) = ResolveSliceRange(b.TextLayout, b.SliceStartLine, b.SliceEndLine);
            if (TryGetSlicePositionRect(b.TextLayout, s, e, pos.CharOffset, b.TextBounds.TopLeft, i == slices.Count - 1, out var rect))
                return new Rect(rect.X, rect.Y, 1.5, Math.Max(14, rect.Height));
        }
        var last = slices[^1];
        var fallback = GetPositionRect(last.TextLayout!, pos.CharOffset, last.TextBounds.TopLeft);
        return new Rect(fallback.X, fallback.Y, 1.5, Math.Max(14, fallback.Height));
    }

    public static Rect GetPositionRect(TextLayout tl, int charOffset, Point origin)
    {
        TryGetSlicePositionRect(tl, 0, tl.TextLines.Count, charOffset, origin, isLastSlice: true, out var rect);
        return rect;
    }

    private static bool TryGetSlicePositionRect(TextLayout tl, int startLine, int endLine, int charOffset, Point origin, bool isLastSlice, out Rect rect)
    {
        if (endLine <= startLine)
        {
            rect = new Rect(origin.X, origin.Y, 1.5, 16);
            return isLastSlice;
        }
        double y = 0;
        int clamped = Math.Max(0, charOffset);
        for (int li = startLine; li < endLine; li++)
        {
            var line = tl.TextLines[li];
            int lineStart = line.FirstTextSourceIndex;
            int lineEnd = lineStart + line.Length;
            bool isFinalLine = isLastSlice && li == endLine - 1;
            if ((clamped >= lineStart && clamped < lineEnd) || isFinalLine || (li == startLine && clamped < lineStart && isLastSlice))
            {
                double x = line.GetDistanceFromCharacterHit(new CharacterHit(Math.Clamp(clamped, lineStart, lineEnd)));
                rect = new Rect(origin.X + x, origin.Y + y, 1.5, Math.Max(12, line.Height));
                return true;
            }
            y += line.Height;
        }
        rect = new Rect(origin.X, origin.Y, 1.5, 16);
        return false;
    }

    public static IReadOnlyList<Rect> GetSelectionRects(FlowLayoutDocument layout, FlowSelection sel)
    {
        var norm = sel.Normalized();
        if (norm.IsEmpty) return [];
        var rects = new List<Rect>();

        for (int i = norm.Start.BlockIndex; i <= norm.End.BlockIndex; i++)
        {
            var slices = layout.GetBlockSlices(i);
            if (slices.Count == 0) continue;

            if (slices[0].Block is FlowTableBlock && norm.Start.BlockIndex == norm.End.BlockIndex && norm.Start.IsInTable)
            {
                var cell = slices[0].TableCells.FirstOrDefault(c => c.Row == norm.Start.TableRow && c.Col == norm.Start.TableCol);
                if (cell is not null)
                    rects.AddRange(GetRangeRectsSlice(cell.Layout, cell.TextBounds.TopLeft, norm.Start.CharOffset, norm.End.CharOffset, 0, -1));
                continue;
            }

            if (slices[0].Block is FlowParagraphBlock p)
            {
                int a = i == norm.Start.BlockIndex ? norm.Start.CharOffset : 0;
                int z = i == norm.End.BlockIndex ? norm.End.CharOffset : p.PlainText.Length;
                for (int si = 0; si < slices.Count; si++)
                {
                    var b = slices[si];
                    if (b.TextLayout is null) continue;
                    rects.AddRange(GetRangeRectsSlice(b.TextLayout, b.TextBounds.TopLeft, a, z, b.SliceStartLine, b.SliceEndLine));
                }
            }
        }
        return rects;
    }

    public static IReadOnlyList<Rect> GetTextRangeRects(FlowLayoutDocument layout, int blockIndex, int start, int length, int tableRow = -1, int tableCol = -1)
    {
        if (length <= 0) return [];
        var slices = layout.GetBlockSlices(blockIndex);
        if (slices.Count == 0) return [];
        if (tableRow >= 0 && tableCol >= 0)
        {
            var cell = slices[0].TableCells.FirstOrDefault(c => c.Row == tableRow && c.Col == tableCol);
            return cell is null ? [] : GetRangeRectsSlice(cell.Layout, cell.TextBounds.TopLeft, start, start + length, 0, -1);
        }

        var rects = new List<Rect>();
        for (int si = 0; si < slices.Count; si++)
        {
            var b = slices[si];
            if (b.TextLayout is null) continue;
            rects.AddRange(GetRangeRectsSlice(b.TextLayout, b.TextBounds.TopLeft, start, start + length, b.SliceStartLine, b.SliceEndLine));
        }
        return rects;
    }

    private static List<Rect> GetRangeRectsSlice(TextLayout tl, Point origin, int start, int end, int sliceStart, int sliceEnd)
    {
        var rects = new List<Rect>();
        if (end <= start) return rects;
        var (s, e) = ResolveSliceRange(tl, sliceStart, sliceEnd);
        double y = 0;
        for (int li = s; li < e; li++)
        {
            var line = tl.TextLines[li];
            int ls = line.FirstTextSourceIndex;
            int le = ls + line.Length;
            if (le > start && ls < end)
            {
                int a = Math.Max(ls, start);
                int b = Math.Min(le, end);
                double x1 = line.GetDistanceFromCharacterHit(new CharacterHit(a));
                double x2 = line.GetDistanceFromCharacterHit(new CharacterHit(b));
                if (x2 > x1) rects.Add(new Rect(origin.X + x1, origin.Y + y, x2 - x1, Math.Max(12, line.Height)));
            }
            y += line.Height;
        }
        return rects;
    }

    public static int GetPageNumberForPosition(FlowLayoutDocument layout, FlowPosition pos)
    {
        var slices = layout.GetBlockSlices(pos.BlockIndex);
        if (slices.Count == 0) return 1;

        if (pos.IsInTable)
        {
            var cell = slices[0].TableCells.FirstOrDefault(c => c.Row == pos.TableRow && c.Col == pos.TableCol);
            if (cell is not null)
            {
                var p = layout.Pages.FirstOrDefault(pg => pg.SheetRect.Contains(cell.Bounds.Center));
                if (p is not null) return p.PageIndex + 1;
            }
        }

        for (int si = 0; si < slices.Count; si++)
        {
            var b = slices[si];
            if (b.TextLayout is null) return b.PageIndex + 1;
            var (s, e) = ResolveSliceRange(b.TextLayout, b.SliceStartLine, b.SliceEndLine);
            if (e > s)
            {
                int firstChar = b.TextLayout.TextLines[s].FirstTextSourceIndex;
                int lastChar = b.TextLayout.TextLines[e - 1].FirstTextSourceIndex + b.TextLayout.TextLines[e - 1].Length;
                if (pos.CharOffset >= firstChar && (pos.CharOffset < lastChar || si == slices.Count - 1))
                    return b.PageIndex + 1;
            }
        }
        return slices[^1].PageIndex + 1;
    }

    private static (int Start, int End) ResolveSliceRange(TextLayout tl, int sliceStart, int sliceEnd)
    {
        int total = tl.TextLines.Count;
        int s = Math.Clamp(sliceStart, 0, total);
        int e = sliceEnd < 0 ? total : Math.Clamp(sliceEnd, s, total);
        return (s, e);
    }

    public static (int Start, int Length) GetWordBoundsAt(string text, int offset)
    {
        if (string.IsNullOrEmpty(text)) return (0, 0);
        int i = Math.Clamp(offset, 0, text.Length - 1);
        bool isWord = char.IsLetterOrDigit(text[i]) || text[i] == '_';
        int a = i, b = i;
        while (a > 0 && (char.IsLetterOrDigit(text[a - 1]) || text[a - 1] == '_') == isWord) a--;
        while (b < text.Length && (char.IsLetterOrDigit(text[b]) || text[b] == '_') == isWord) b++;
        return (a, Math.Max(0, b - a));
    }
}
