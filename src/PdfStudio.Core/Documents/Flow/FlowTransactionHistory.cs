namespace PdfStudio.Core.Documents.Flow;

public readonly record struct FlowPosition(int BlockIndex, int CharOffset, int TableRow = -1, int TableCol = -1)
    : IComparable<FlowPosition>
{
    public bool IsInTable => TableRow >= 0 && TableCol >= 0;

    public int CompareTo(FlowPosition other)
    {
        int c = BlockIndex.CompareTo(other.BlockIndex);
        if (c != 0) return c;
        c = TableRow.CompareTo(other.TableRow);
        if (c != 0) return c;
        c = TableCol.CompareTo(other.TableCol);
        if (c != 0) return c;
        return CharOffset.CompareTo(other.CharOffset);
    }

    public static bool operator <(FlowPosition a, FlowPosition b) => a.CompareTo(b) < 0;
    public static bool operator >(FlowPosition a, FlowPosition b) => a.CompareTo(b) > 0;
    public static bool operator <=(FlowPosition a, FlowPosition b) => a.CompareTo(b) <= 0;
    public static bool operator >=(FlowPosition a, FlowPosition b) => a.CompareTo(b) >= 0;
}

public readonly record struct FlowSelection(FlowPosition Anchor, FlowPosition Active)
{
    public static FlowSelection Zero { get; } = new(new FlowPosition(0, 0), new FlowPosition(0, 0));

    public bool IsEmpty => Anchor == Active;
    public FlowPosition Start => Anchor <= Active ? Anchor : Active;
    public FlowPosition End => Anchor <= Active ? Active : Anchor;
    public FlowSelection Normalized() => new(Start, End);
}

public enum FlowTransactionKind
{
    InsertText,
    DeleteRange,
    FormatRange,
    ParagraphMutation,
    TableMutation,
    ImageMutation,
    PageSettingsMutation,
    BulkReplace
}

public sealed record FlowHistoryEntry(
    FlowTransactionKind Kind,
    FlowDocument Snapshot,
    FlowSelection Selection,
    DateTime TimestampUtc,
    bool BreaksCoalescing = false);

/// <summary>
/// Atomic document transaction history with 500ms typing coalescing and bounded memory.
/// Immutable package bytes are shared by reference across snapshots.
/// </summary>
public sealed class FlowTransactionHistory
{
    public const int MaxEntries = 150;
    public static readonly TimeSpan CoalesceWindow = TimeSpan.FromMilliseconds(500);

    private readonly List<FlowHistoryEntry> _undo = [];
    private readonly List<FlowHistoryEntry> _redo = [];
    private FlowTransactionKind? _lastKind;
    private FlowPosition? _lastCaret;
    private DateTime _lastTimestampUtc = DateTime.MinValue;
    private bool _lastHadBreak;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;

    public void Record(
        FlowTransactionKind kind,
        FlowDocument beforeSnapshot,
        FlowSelection beforeSelection,
        FlowPosition afterCaret,
        bool breaksCoalescing = false,
        DateTime? nowUtc = null)
    {
        var ts = nowUtc ?? DateTime.UtcNow;
        bool canCoalesce =
            !breaksCoalescing &&
            !_lastHadBreak &&
            _undo.Count > 0 &&
            kind is FlowTransactionKind.InsertText or FlowTransactionKind.DeleteRange &&
            _lastKind == kind &&
            ts - _lastTimestampUtc <= CoalesceWindow &&
            _lastCaret.HasValue &&
            _lastCaret.Value.BlockIndex == beforeSelection.Active.BlockIndex &&
            _lastCaret.Value.TableRow == beforeSelection.Active.TableRow &&
            _lastCaret.Value.TableCol == beforeSelection.Active.TableCol &&
            Math.Abs(_lastCaret.Value.CharOffset - beforeSelection.Active.CharOffset) <= 1;

        if (!canCoalesce)
        {
            _undo.Add(new FlowHistoryEntry(kind, beforeSnapshot.Clone(includeBaselines: true), beforeSelection, ts, breaksCoalescing));
            if (_undo.Count > MaxEntries) _undo.RemoveAt(0);
        }

        _redo.Clear();
        _lastKind = kind;
        _lastCaret = afterCaret;
        _lastTimestampUtc = ts;
        _lastHadBreak = breaksCoalescing;
    }

    public FlowHistoryEntry? Undo(FlowDocument currentDoc, FlowSelection currentSelection)
    {
        if (_undo.Count == 0) return null;
        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(new FlowHistoryEntry(entry.Kind, currentDoc.Clone(includeBaselines: true), currentSelection, DateTime.UtcNow, true));
        ResetCoalescing();
        return entry;
    }

    public FlowHistoryEntry? Redo(FlowDocument currentDoc, FlowSelection currentSelection)
    {
        if (_redo.Count == 0) return null;
        var entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(new FlowHistoryEntry(entry.Kind, currentDoc.Clone(includeBaselines: true), currentSelection, DateTime.UtcNow, true));
        ResetCoalescing();
        return entry;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        ResetCoalescing();
    }

    public void ResetCoalescing()
    {
        _lastKind = null;
        _lastCaret = null;
        _lastTimestampUtc = DateTime.MinValue;
        _lastHadBreak = true;
    }
}
