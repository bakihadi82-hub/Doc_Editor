using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.ViewModels;

public sealed partial class RichDocWorkspaceViewModel
{
    public void InsertTextAtCaret(string text, bool isTyping = true)
    {
        if (IsReadOnly) return;
        if (string.IsNullOrEmpty(text)) return;
        if (Document.Blocks.Count == 0) Document.Blocks.Add(new FlowParagraphBlock());
        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var sel = new FlowSelection(ClampPosition(Selection.Start), ClampPosition(Selection.End));
        bool breaks = normalized.Any(c => char.IsWhiteSpace(c) || c == '\n') || !sel.IsEmpty || !isTyping;
        RecordUndo(FlowTransactionKind.InsertText, sel.Start, breaks);

        if (!sel.IsEmpty) DeleteSelectionInternal(sel);
        var caret = ClampPosition(Selection.Active);
        var block = Document.Blocks[caret.BlockIndex];

        if (block is FlowTableBlock tbl && caret.IsInTable)
        {
            var cell = tbl.GetCell(caret.TableRow, caret.TableCol);
            if (cell is not null)
            {
                string cur = cell.Text;
                int off = Math.Clamp(caret.CharOffset, 0, cur.Length);
                cell.Text = cur.Insert(off, normalized);
                tbl.BumpRevision();
                var nextPos = new FlowPosition(caret.BlockIndex, off + normalized.Length, caret.TableRow, caret.TableCol);
                _suppressSelectionInvalidate = true;
                try { Selection = new FlowSelection(nextPos, nextPos); }
                finally { _suppressSelectionInvalidate = false; }
                SyncSingleBlockAdapter(caret.BlockIndex);
                CommitMutation(skipSpellCheck: false, structureOrHeadingChanged: false, listChanged: false);
            }
            return;
        }

        if (block is not FlowParagraphBlock p)
        {
            var newPara = new FlowParagraphBlock();
            int insIdx = Math.Clamp(caret.BlockIndex + 1, 0, Document.Blocks.Count);
            Document.Blocks.Insert(insIdx, newPara);
            newPara.InsertText(0, normalized);
            RebuildBlockAdapters();
            var nextPos = new FlowPosition(insIdx, normalized.Length);
            Selection = new FlowSelection(nextPos, nextPos);
            CommitMutation();
            return;
        }

        var parts = normalized.Split('\n');
        var template = p.GetRunAtOffset(caret.CharOffset).CloneWithText(string.Empty);
        if (parts.Length == 1)
        {
            p.InsertText(caret.CharOffset, parts[0], template);
            var nextPos = new FlowPosition(caret.BlockIndex, caret.CharOffset + parts[0].Length);
            _suppressSelectionInvalidate = true;
            try { Selection = new FlowSelection(nextPos, nextPos); }
            finally { _suppressSelectionInvalidate = false; }
            SyncSingleBlockAdapter(caret.BlockIndex);
            CommitMutation(
                skipSpellCheck: false,
                structureOrHeadingChanged: FlowStyleIds.IsHeading(p.StyleId),
                listChanged: false);
        }
        else
        {
            int curBlockIdx = caret.BlockIndex;
            int curOffset = caret.CharOffset;
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0)
                {
                    SplitParagraphInternal(curBlockIdx, curOffset);
                    curBlockIdx++;
                    curOffset = 0;
                }
                if (parts[i].Length > 0 && Document.Blocks[curBlockIdx] is FlowParagraphBlock targetP)
                {
                    targetP.InsertText(curOffset, parts[i], template);
                    curOffset += parts[i].Length;
                }
            }
            RebuildBlockAdapters();
            var nextPos = new FlowPosition(curBlockIdx, curOffset);
            Selection = new FlowSelection(nextPos, nextPos);
            CommitMutation();
        }

        RequestEnsurePositionVisible?.Invoke(Selection.Active);
    }

    public void InsertNewLine(bool hardPageBreak = false)
    {
        if (IsReadOnly) return;
        if (hardPageBreak) { InsertPageBreak(); return; }
        if (Document.Blocks.Count == 0) Document.Blocks.Add(new FlowParagraphBlock());
        var sel = new FlowSelection(ClampPosition(Selection.Start), ClampPosition(Selection.End));
        RecordUndo(FlowTransactionKind.InsertText, sel.Start, breaksCoalescing: true);
        if (!sel.IsEmpty) DeleteSelectionInternal(sel);
        var caret = ClampPosition(Selection.Active);
        var block = Document.Blocks[caret.BlockIndex];

        if (block is FlowTableBlock && caret.IsInTable)
        {
            InsertTextAtCaret("\n", isTyping: false);
            return;
        }

        if (block is FlowParagraphBlock p)
        {
            // Pressing Enter on an empty list item exits the list cleanly.
            if (p.ListKind != FlowListKind.None && p.PlainText.Length == 0)
            {
                if (p.ListLevel > 0) p.ListLevel--;
                else p.ListKind = FlowListKind.None;
                SyncSingleBlockAdapter(caret.BlockIndex);
                RenumberLists();
                CommitMutation();
                return;
            }
            SplitParagraphInternal(caret.BlockIndex, caret.CharOffset);
            RebuildBlockAdapters();
            var next = new FlowPosition(caret.BlockIndex + 1, 0);
            Selection = new FlowSelection(next, next);
            CommitMutation();
            RequestEnsurePositionVisible?.Invoke(next);
        }
        else
        {
            int ins = Math.Clamp(caret.BlockIndex + 1, 0, Document.Blocks.Count);
            Document.Blocks.Insert(ins, new FlowParagraphBlock());
            RebuildBlockAdapters();
            var next = new FlowPosition(ins, 0);
            Selection = new FlowSelection(next, next);
            CommitMutation();
        }
    }

    private void SplitParagraphInternal(int blockIdx, int offset)
    {
        var p = (FlowParagraphBlock)Document.Blocks[blockIdx];
        int len = p.PlainText.Length;
        int cut = Math.Clamp(offset, 0, len);
        var tailRuns = cut < len ? p.ExtractRuns(cut, len - cut) : [p.GetRunAtOffset(cut).CloneWithText(string.Empty)];
        if (cut < len) p.DeleteRange(cut, len - cut);

        var nextStyle = FlowStyleIds.IsHeading(p.StyleId) && cut == len ? FlowStyleIds.Normal : p.StyleId;
        var next = new FlowParagraphBlock
        {
            StyleId = nextStyle,
            Alignment = p.Alignment,
            LineSpacing = p.LineSpacing,
            SpaceBeforePt = nextStyle == FlowStyleIds.Normal && FlowStyleIds.IsHeading(p.StyleId) ? 0 : p.SpaceBeforePt,
            SpaceAfterPt = p.SpaceAfterPt,
            LeftIndentPt = p.LeftIndentPt,
            RightIndentPt = p.RightIndentPt,
            FirstLineIndentPt = p.FirstLineIndentPt,
            ListKind = nextStyle == FlowStyleIds.Normal && FlowStyleIds.IsHeading(p.StyleId) ? FlowListKind.None : p.ListKind,
            ListLevel = p.ListLevel,
            Runs = tailRuns.Count > 0 ? tailRuns : [new FlowRun()]
        };
        Document.Blocks.Insert(blockIdx + 1, next);
    }

    public void DeleteBackward()
    {
        if (IsReadOnly) return;
        if (Document.Blocks.Count == 0) Document.Blocks.Add(new FlowParagraphBlock());
        var sel = new FlowSelection(ClampPosition(Selection.Start), ClampPosition(Selection.End));
        var caret = ClampPosition(Selection.Active);
        if (sel.IsEmpty && caret.BlockIndex == 0 && caret.CharOffset == 0 && !caret.IsInTable &&
            (Document.Blocks[0] is not FlowParagraphBlock p0 || p0.ListKind == FlowListKind.None))
        {
            return;
        }

        RecordUndo(FlowTransactionKind.DeleteRange, sel.Start, !sel.IsEmpty);
        if (!sel.IsEmpty)
        {
            DeleteSelectionInternal(sel);
            CommitMutation();
            return;
        }

        var block = Document.Blocks[caret.BlockIndex];
        if (block is FlowTableBlock tbl && caret.IsInTable)
        {
            var cell = tbl.GetCell(caret.TableRow, caret.TableCol);
            if (cell is not null && caret.CharOffset > 0)
            {
                string t = cell.Text;
                int off = Math.Clamp(caret.CharOffset, 1, t.Length);
                cell.Text = t.Remove(off - 1, 1);
                tbl.BumpRevision();
                var np = new FlowPosition(caret.BlockIndex, off - 1, caret.TableRow, caret.TableCol);
                _suppressSelectionInvalidate = true;
                try { Selection = new FlowSelection(np, np); }
                finally { _suppressSelectionInvalidate = false; }
                SyncSingleBlockAdapter(caret.BlockIndex);
                CommitMutation(skipSpellCheck: false, structureOrHeadingChanged: false, listChanged: false);
            }
            return;
        }

        if (block is FlowParagraphBlock p)
        {
            if (caret.CharOffset > 0)
            {
                p.DeleteRange(caret.CharOffset - 1, 1);
                var np = new FlowPosition(caret.BlockIndex, caret.CharOffset - 1);
                _suppressSelectionInvalidate = true;
                try { Selection = new FlowSelection(np, np); }
                finally { _suppressSelectionInvalidate = false; }
                SyncSingleBlockAdapter(caret.BlockIndex);
                CommitMutation(
                    skipSpellCheck: false,
                    structureOrHeadingChanged: FlowStyleIds.IsHeading(p.StyleId),
                    listChanged: false);
                return;
            }
            if (p.ListKind != FlowListKind.None)
            {
                if (p.ListLevel > 0) p.ListLevel--;
                else p.ListKind = FlowListKind.None;
                p.BumpRevision();
                SyncSingleBlockAdapter(caret.BlockIndex);
                RenumberLists();
                CommitMutation();
                return;
            }
            if (caret.BlockIndex > 0)
            {
                if (Document.Blocks[caret.BlockIndex - 1] is FlowParagraphBlock prevP)
                {
                    int joinOff = prevP.PlainText.Length;
                    foreach (var r in p.Runs) prevP.Runs.Add(r.Clone());
                    prevP.MergeAdjacentRuns();
                    Document.Blocks.RemoveAt(caret.BlockIndex);
                    RebuildBlockAdapters();
                    var np = new FlowPosition(caret.BlockIndex - 1, joinOff);
                    Selection = new FlowSelection(np, np);
                    CommitMutation();
                }
                else
                {
                    Document.Blocks.RemoveAt(caret.BlockIndex - 1);
                    RebuildBlockAdapters();
                    var np = new FlowPosition(caret.BlockIndex - 1, 0);
                    Selection = new FlowSelection(np, np);
                    CommitMutation();
                }
            }
        }
        else if (Document.Blocks.Count > 1)
        {
            Document.Blocks.RemoveAt(caret.BlockIndex);
            RebuildBlockAdapters();
            var np = ClampPosition(new FlowPosition(Math.Max(0, caret.BlockIndex - 1), 0));
            Selection = new FlowSelection(np, np);
            CommitMutation();
        }
    }

    public void DeleteForward()
    {
        if (IsReadOnly) return;
        if (Document.Blocks.Count == 0) Document.Blocks.Add(new FlowParagraphBlock());
        var sel = new FlowSelection(ClampPosition(Selection.Start), ClampPosition(Selection.End));
        var caret = ClampPosition(Selection.Active);
        if (sel.IsEmpty && !caret.IsInTable && caret.BlockIndex == Document.Blocks.Count - 1 &&
            Document.Blocks[^1] is FlowParagraphBlock pLast && caret.CharOffset >= pLast.PlainText.Length)
        {
            return;
        }

        RecordUndo(FlowTransactionKind.DeleteRange, sel.Start, !sel.IsEmpty);
        if (!sel.IsEmpty)
        {
            DeleteSelectionInternal(sel);
            CommitMutation();
            return;
        }

        var block = Document.Blocks[caret.BlockIndex];
        if (block is FlowTableBlock tbl && caret.IsInTable)
        {
            var cell = tbl.GetCell(caret.TableRow, caret.TableCol);
            if (cell is not null && caret.CharOffset < cell.Text.Length)
            {
                cell.Text = cell.Text.Remove(caret.CharOffset, 1);
                tbl.BumpRevision();
                SyncSingleBlockAdapter(caret.BlockIndex);
                CommitMutation(skipSpellCheck: false, structureOrHeadingChanged: false, listChanged: false);
            }
            return;
        }

        if (block is FlowParagraphBlock p)
        {
            if (caret.CharOffset < p.PlainText.Length)
            {
                p.DeleteRange(caret.CharOffset, 1);
                SyncSingleBlockAdapter(caret.BlockIndex);
                CommitMutation(
                    skipSpellCheck: false,
                    structureOrHeadingChanged: FlowStyleIds.IsHeading(p.StyleId),
                    listChanged: false);
            }
            else if (caret.BlockIndex + 1 < Document.Blocks.Count)
            {
                if (Document.Blocks[caret.BlockIndex + 1] is FlowParagraphBlock nextP)
                {
                    foreach (var r in nextP.Runs) p.Runs.Add(r.Clone());
                    p.MergeAdjacentRuns();
                    Document.Blocks.RemoveAt(caret.BlockIndex + 1);
                    RebuildBlockAdapters();
                    CommitMutation();
                }
                else
                {
                    Document.Blocks.RemoveAt(caret.BlockIndex + 1);
                    RebuildBlockAdapters();
                    CommitMutation();
                }
            }
        }
    }

    public void DeleteSelection()
    {
        if (IsReadOnly) return;
        var sel = Selection.Normalized();
        if (sel.IsEmpty) return;
        RecordUndo(FlowTransactionKind.DeleteRange, sel.Start, breaksCoalescing: true);
        DeleteSelectionInternal(sel);
        CommitMutation();
    }

    private void DeleteSelectionInternal(FlowSelection sel)
    {
        var a = ClampPosition(sel.Start);
        var b = ClampPosition(sel.End);
        if (a == b) return;

        if (a.BlockIndex == b.BlockIndex)
        {
            var blk = Document.Blocks[a.BlockIndex];
            if (blk is FlowParagraphBlock p)
            {
                p.DeleteRange(a.CharOffset, b.CharOffset - a.CharOffset);
                SyncSingleBlockAdapter(a.BlockIndex);
            }
            else if (blk is FlowTableBlock tbl && a.IsInTable && a.TableRow == b.TableRow && a.TableCol == b.TableCol)
            {
                var cell = tbl.GetCell(a.TableRow, a.TableCol);
                if (cell is not null)
                {
                    string t = cell.Text;
                    int ca = Math.Clamp(a.CharOffset, 0, t.Length);
                    int cb = Math.Clamp(b.CharOffset, ca, t.Length);
                    cell.Text = t.Remove(ca, cb - ca);
                    SyncSingleBlockAdapter(a.BlockIndex);
                }
            }
            Selection = new FlowSelection(a, a);
            return;
        }

        if (Document.Blocks[a.BlockIndex] is FlowParagraphBlock startP)
            startP.DeleteRange(a.CharOffset, startP.PlainText.Length - a.CharOffset);

        if (Document.Blocks[b.BlockIndex] is FlowParagraphBlock endP && Document.Blocks[a.BlockIndex] is FlowParagraphBlock mergedP)
        {
            var tail = endP.ExtractRuns(b.CharOffset, endP.PlainText.Length - b.CharOffset);
            foreach (var r in tail) mergedP.Runs.Add(r);
            mergedP.MergeAdjacentRuns();
        }

        int removeFrom = a.BlockIndex + 1;
        int removeCount = b.BlockIndex - a.BlockIndex;
        if (removeFrom < Document.Blocks.Count && removeCount > 0)
        {
            Document.Blocks.RemoveRange(removeFrom, Math.Min(removeCount, Document.Blocks.Count - removeFrom));
        }

        RebuildBlockAdapters();
        Selection = new FlowSelection(a, a);
    }

    public void HandleTab(bool shift)
    {
        if (IsReadOnly) return;
        var caret = Selection.Active;
        var block = Document.Blocks[Math.Clamp(caret.BlockIndex, 0, Document.Blocks.Count - 1)];
        if (block is FlowTableBlock tbl && caret.IsInTable)
        {
            int r = caret.TableRow, c = caret.TableCol;
            if (shift) { c--; if (c < 0) { r--; c = r >= 0 ? tbl.Rows[r].Cells.Count - 1 : 0; } }
            else
            {
                c++;
                if (c >= tbl.Rows[r].Cells.Count)
                {
                    c = 0; r++;
                    if (r >= tbl.Rows.Count) { AddTableRow(); r = tbl.Rows.Count - 1; }
                }
            }
            if (r >= 0 && r < tbl.Rows.Count)
            {
                var next = new FlowPosition(caret.BlockIndex, tbl.Rows[r].Cells[c].Text.Length, r, c);
                Selection = new FlowSelection(next, next);
            }
            return;
        }
        if (block is FlowParagraphBlock p && p.ListKind != FlowListKind.None)
        {
            if (shift) DecreaseIndent();
            else IncreaseIndent();
            return;
        }
        InsertTextAtCaret(shift ? string.Empty : "\t", isTyping: false);
    }

    public List<FlowBlock> ExtractSelectedBlocks()
    {
        var sel = Selection.Normalized();
        if (sel.IsEmpty) return [];
        var a = ClampPosition(sel.Start);
        var b = ClampPosition(sel.End);
        var result = new List<FlowBlock>();

        if (a.BlockIndex == b.BlockIndex)
        {
            if (Document.Blocks[a.BlockIndex] is FlowParagraphBlock p)
                result.Add(new FlowParagraphBlock { StyleId = p.StyleId, Alignment = p.Alignment, ListKind = p.ListKind, Runs = p.ExtractRuns(a.CharOffset, b.CharOffset - a.CharOffset) });
            else if (Document.Blocks[a.BlockIndex] is FlowTableBlock tbl && a.IsInTable && a.TableRow == b.TableRow && a.TableCol == b.TableCol)
            {
                string txt = tbl.GetCell(a.TableRow, a.TableCol)?.Text ?? string.Empty;
                int ca = Math.Clamp(a.CharOffset, 0, txt.Length), cb = Math.Clamp(b.CharOffset, ca, txt.Length);
                result.Add(new FlowParagraphBlock { Runs = [new FlowRun { Text = txt[ca..cb] }] });
            }
            return result;
        }

        for (int i = a.BlockIndex; i <= b.BlockIndex; i++)
        {
            var blk = Document.Blocks[i];
            if (i == a.BlockIndex && blk is FlowParagraphBlock sp)
                result.Add(new FlowParagraphBlock { StyleId = sp.StyleId, Alignment = sp.Alignment, ListKind = sp.ListKind, Runs = sp.ExtractRuns(a.CharOffset, sp.PlainText.Length - a.CharOffset) });
            else if (i == b.BlockIndex && blk is FlowParagraphBlock ep)
                result.Add(new FlowParagraphBlock { StyleId = ep.StyleId, Alignment = ep.Alignment, ListKind = ep.ListKind, Runs = ep.ExtractRuns(0, b.CharOffset) });
            else result.Add(blk.Clone(false));
        }
        return result;
    }

    public void PasteBlocks(IReadOnlyList<FlowBlock> incoming)
    {
        if (IsReadOnly) return;
        if (incoming.Count == 0) return;
        if (incoming.Count == 1 && incoming[0] is FlowParagraphBlock single)
        {
            var sel = Selection.Normalized();
            RecordUndo(FlowTransactionKind.InsertText, sel.Start, breaksCoalescing: true);
            if (!sel.IsEmpty) DeleteSelectionInternal(sel);
            var caret = Selection.Active;
            if (Document.Blocks[caret.BlockIndex] is FlowParagraphBlock target)
            {
                int off = caret.CharOffset;
                foreach (var run in single.Runs)
                {
                    target.InsertText(off, run.Text, run);
                    off += run.Text.Length;
                }
                SyncSingleBlockAdapter(caret.BlockIndex);
                Selection = new FlowSelection(new FlowPosition(caret.BlockIndex, off), new FlowPosition(caret.BlockIndex, off));
                CommitMutation();
                return;
            }
        }

        var norm = Selection.Normalized();
        RecordUndo(FlowTransactionKind.BulkReplace, norm.Start, breaksCoalescing: true);
        if (!norm.IsEmpty) DeleteSelectionInternal(norm);
        int insAt = Math.Clamp(Selection.Active.BlockIndex + 1, 0, Document.Blocks.Count);
        foreach (var b in incoming) Document.Blocks.Insert(insAt++, b.Clone(false));
        RebuildBlockAdapters();
        var np = ClampPosition(new FlowPosition(insAt - 1, 0));
        Selection = new FlowSelection(np, np);
        CommitMutation();
    }

    public void SelectAll()
    {
        if (Document.Blocks.Count == 0) return;
        var last = Document.Blocks[^1];
        var end = last is FlowParagraphBlock p ? new FlowPosition(Document.Blocks.Count - 1, p.PlainText.Length)
            : new FlowPosition(Document.Blocks.Count - 1, 0);
        Selection = new FlowSelection(new FlowPosition(0, 0), end);
    }

    public void InsertPageBreak()
    {
        if (IsReadOnly) return;
        RecordUndo(FlowTransactionKind.ParagraphMutation, Selection.Active, true);
        int ins = Math.Clamp(Selection.Active.BlockIndex + 1, 0, Document.Blocks.Count);
        Document.Blocks.Insert(ins, new FlowPageBreakBlock());
        Document.Blocks.Insert(ins + 1, new FlowParagraphBlock());
        RebuildBlockAdapters();
        var np = new FlowPosition(ins + 1, 0);
        Selection = new FlowSelection(np, np);
        CommitMutation();
    }

    [RelayCommand] private void InsertPageBreakCmd() => InsertPageBreak();

    [RelayCommand]
    private void InsertHorizontalRule()
    {
        RecordUndo(FlowTransactionKind.ParagraphMutation, Selection.Active, true);
        int ins = Math.Clamp(Selection.Active.BlockIndex + 1, 0, Document.Blocks.Count);
        Document.Blocks.Insert(ins, new FlowHorizontalRuleBlock());
        Document.Blocks.Insert(ins + 1, new FlowParagraphBlock());
        RebuildBlockAdapters();
        var np = new FlowPosition(ins + 1, 0);
        Selection = new FlowSelection(np, np);
        CommitMutation();
    }

    public void InsertInlineImage(byte[] imageBytes, string mimeType, double widthPt, double heightPt, string altText = "")
    {
        if (IsReadOnly) return;
        if (imageBytes.Length == 0) return;
        RecordUndo(FlowTransactionKind.ImageMutation, Selection.Active, true);
        double maxW = Math.Max(72, Document.PageSettings.ContentWidthPt);
        double scale = widthPt > maxW ? maxW / widthPt : 1.0;
        var img = new FlowImageBlock
        {
            ImageBytes = imageBytes,
            MimeType = string.IsNullOrWhiteSpace(mimeType) ? "image/png" : mimeType,
            WidthPt = Math.Max(24, widthPt * scale),
            HeightPt = Math.Max(24, heightPt * scale),
            AltText = altText
        };
        int ins = Math.Clamp(Selection.Active.BlockIndex + 1, 0, Document.Blocks.Count);
        Document.Blocks.Insert(ins, img);
        Document.Blocks.Insert(ins + 1, new FlowParagraphBlock());
        RebuildBlockAdapters();
        var np = new FlowPosition(ins + 1, 0);
        Selection = new FlowSelection(np, np);
        CommitMutation();
    }

    public void UpdatePageMargins(double topPt, double bottomPt, double leftPt, double rightPt, bool recordUndo = true)
    {
        if (recordUndo) RecordUndo(FlowTransactionKind.PageSettingsMutation, Selection.Active, true);
        Document.PageSettings.MarginTopPt = Math.Clamp(topPt, 18, 216);
        Document.PageSettings.MarginBottomPt = Math.Clamp(bottomPt, 18, 216);
        Document.PageSettings.MarginLeftPt = Math.Clamp(leftPt, 18, 216);
        Document.PageSettings.MarginRightPt = Math.Clamp(rightPt, 18, 216);
        CommitMutation(skipSpellCheck: true);
        NotifyPageSetupFlags();
    }

    public void UpdateActiveParagraphIndents(double leftPt, double rightPt, double firstLinePt, bool recordUndo = true)
    {
        if (SelectedBlock?.BackingParagraph is not { } p) return;
        if (recordUndo) RecordUndo(FlowTransactionKind.ParagraphMutation, Selection.Active, true);
        p.LeftIndentPt = Math.Clamp(leftPt, 0, 288);
        p.RightIndentPt = Math.Clamp(rightPt, 0, 288);
        p.FirstLineIndentPt = Math.Clamp(firstLinePt, -72, 144);
        p.BumpRevision();
        CommitMutation(skipSpellCheck: true, structureOrHeadingChanged: false, listChanged: false);
    }

    public void BeginContinuousRulerEdit() => RecordUndo(FlowTransactionKind.PageSettingsMutation, Selection.Active, true);

    private void SyncSingleBlockAdapter(int blockIdx)
    {
        if (blockIdx >= 0 && blockIdx < Blocks.Count) Blocks[blockIdx].SyncFromBacking();
    }

    private void CommitMutation(bool skipSpellCheck = false, bool structureOrHeadingChanged = true, bool listChanged = true)
    {
        IsDirty = true;
        if (listChanged) RenumberLists();
        UpdateMetadataBadges(outlineChanged: structureOrHeadingChanged);
        if (structureOrHeadingChanged || listChanged) NotifyFormattingFlags();
        BumpDocumentVersion();
        if (!skipSpellCheck) ScheduleSpellCheck();
    }
}
