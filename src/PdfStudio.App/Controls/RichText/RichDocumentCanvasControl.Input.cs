using Avalonia.Controls;
using Avalonia.Input;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.SpellCheck;

namespace PdfStudio.App.Controls.RichText;

public sealed partial class RichDocumentCanvasControl
{
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var vm = Workspace;
        if (vm is null) return;
        Focus();
        EnsureLayout(Bounds.Width);
        if (_layout is null) return;

        var pt = e.GetPosition(this);
        var props = e.GetCurrentPoint(this).Properties;
        var hit = FlowLayoutEngine.HitTestPoint(_layout, pt);

        if (props.IsRightButtonPressed)
        {
            if (vm.Selection.IsEmpty) vm.SetSelectionFromCanvas(new FlowSelection(hit, hit));
            ShowContextFlyout(hit);
            e.Handled = true;
            return;
        }

        if (e.ClickCount == 2)
        {
            SelectWordAt(hit);
            e.Handled = true;
            return;
        }

        if (e.ClickCount >= 3)
        {
            SelectParagraphAt(hit);
            e.Handled = true;
            return;
        }

        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var anchor = shift ? vm.Selection.Anchor : hit;
        vm.SetSelectionFromCanvas(new FlowSelection(anchor, hit));
        _isDraggingSelection = true;
        _preferredCaretX = -1;
        e.Pointer.Capture(this);
        vm.UpdatePageCounts(FlowLayoutEngine.GetPageNumberForPosition(_layout, hit), _layout.Pages.Count);
        ResetCaretBlink();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isDraggingSelection || Workspace is null || _layout is null) return;
        var hit = FlowLayoutEngine.HitTestPoint(_layout, e.GetPosition(this));
        Workspace.SetSelectionFromCanvas(new FlowSelection(Workspace.Selection.Anchor, hit));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_isDraggingSelection)
        {
            _isDraggingSelection = false;
            e.Pointer.Capture(null);
        }
    }

    private void SelectWordAt(FlowPosition pos)
    {
        var vm = Workspace;
        if (vm is null || pos.BlockIndex < 0 || pos.BlockIndex >= vm.Document.Blocks.Count) return;
        string text = GetTextAtPosition(pos);
        var (start, len) = FlowLayoutEngine.GetWordBoundsAt(text, pos.CharOffset);
        vm.SetSelectionFromCanvas(new FlowSelection(
            pos with { CharOffset = start },
            pos with { CharOffset = start + len }));
        ResetCaretBlink();
    }

    private void SelectParagraphAt(FlowPosition pos)
    {
        var vm = Workspace;
        if (vm is null || pos.BlockIndex < 0 || pos.BlockIndex >= vm.Document.Blocks.Count) return;
        string text = GetTextAtPosition(pos);
        vm.SetSelectionFromCanvas(new FlowSelection(
            pos with { CharOffset = 0 },
            pos with { CharOffset = text.Length }));
        ResetCaretBlink();
    }

    private string GetTextAtPosition(FlowPosition pos)
    {
        var vm = Workspace;
        if (vm is null || pos.BlockIndex < 0 || pos.BlockIndex >= vm.Document.Blocks.Count) return string.Empty;
        var blk = vm.Document.Blocks[pos.BlockIndex];
        if (blk is FlowTableBlock tbl && pos.IsInTable)
            return tbl.GetCell(pos.TableRow, pos.TableCol)?.Text ?? string.Empty;
        return blk.GetPlainText();
    }

    private void ShowContextFlyout(FlowPosition hit)
    {
        var vm = Workspace;
        if (vm is null) return;
        var flyout = new MenuFlyout();

        var err = vm.SpellingErrors.FirstOrDefault(e =>
            e.BlockIndex == hit.BlockIndex &&
            e.TableRow == hit.TableRow &&
            e.TableCol == hit.TableCol &&
            hit.CharOffset >= e.StartOffset &&
            hit.CharOffset <= e.StartOffset + e.Length);

        if (!string.IsNullOrEmpty(err.Word))
        {
            var suggestions = vm.GetSuggestionsForError(err);
            if (suggestions.Count > 0)
            {
                foreach (string s in suggestions)
                {
                    var item = new MenuItem { Header = s, FontWeight = Avalonia.Media.FontWeight.SemiBold };
                    item.Click += (_, _) => vm.ReplaceSpellingError(err, s);
                    flyout.Items.Add(item);
                }
            }
            else
            {
                flyout.Items.Add(new MenuItem { Header = "(No suggestions)", IsEnabled = false });
            }
            flyout.Items.Add(new Separator());
            var addItem = new MenuItem { Header = "Add to Dictionary" };
            addItem.Click += (_, _) => vm.AddWordToDictionary(err.Word);
            flyout.Items.Add(addItem);
            var ignoreItem = new MenuItem { Header = "Ignore All" };
            ignoreItem.Click += (_, _) => vm.IgnoreAllWord(err.Word);
            flyout.Items.Add(ignoreItem);
            flyout.Items.Add(new Separator());
        }

        var cut = new MenuItem { Header = "Cut" }; cut.Click += async (_, _) => await CutToClipboardAsync();
        var copy = new MenuItem { Header = "Copy" }; copy.Click += async (_, _) => await CopyToClipboardAsync();
        var paste = new MenuItem { Header = "Paste" }; paste.Click += async (_, _) => await PasteFromClipboardAsync();
        var selAll = new MenuItem { Header = "Select All" }; selAll.Click += (_, _) => { vm.SelectAll(); ResetCaretBlink(); };
        flyout.Items.Add(cut);
        flyout.Items.Add(copy);
        flyout.Items.Add(paste);
        flyout.Items.Add(new Separator());
        flyout.Items.Add(selAll);

        if (vm.IsTableSelected)
        {
            flyout.Items.Add(new Separator());
            var addRow = new MenuItem { Header = "Insert Table Row" }; addRow.Click += (_, _) => vm.AddTableRowCommand.Execute(null);
            var addCol = new MenuItem { Header = "Insert Table Column" }; addCol.Click += (_, _) => vm.AddTableColumnCommand.Execute(null);
            flyout.Items.Add(addRow);
            flyout.Items.Add(addCol);
        }

        flyout.ShowAt(this, showAtPointer: true);
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (Workspace is null || string.IsNullOrEmpty(e.Text) || e.Text == "\r" || e.Text == "\n" || e.Text == "\b") return;
        Workspace.InsertTextAtCaret(e.Text, isTyping: true);
        _preferredCaretX = -1;
        ResetCaretBlink();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var vm = Workspace;
        if (vm is null || e.Handled) return;

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.A: vm.SelectAll(); ResetCaretBlink(); e.Handled = true; return;
                case Key.C: _ = CopyToClipboardAsync(); e.Handled = true; return;
                case Key.X: _ = CutToClipboardAsync(); e.Handled = true; return;
                case Key.V: _ = PasteFromClipboardAsync(); e.Handled = true; return;
                case Key.B: vm.ToggleBoldCommand.Execute(null); e.Handled = true; return;
                case Key.I: vm.ToggleItalicCommand.Execute(null); e.Handled = true; return;
                case Key.U: vm.ToggleUnderlineCommand.Execute(null); e.Handled = true; return;
                case Key.L when !shift: vm.SetAlignmentCommand.Execute("Left"); e.Handled = true; return;
                case Key.E: vm.SetAlignmentCommand.Execute("Center"); e.Handled = true; return;
                case Key.R when !shift: vm.SetAlignmentCommand.Execute("Right"); e.Handled = true; return;
                case Key.J: vm.SetAlignmentCommand.Execute("Justify"); e.Handled = true; return;
                case Key.OemOpenBrackets: vm.ShrinkFontSizeCommand.Execute(null); e.Handled = true; return;
                case Key.OemCloseBrackets: vm.GrowFontSizeCommand.Execute(null); e.Handled = true; return;
                case Key.L when shift: vm.ToggleBulletListCommand.Execute(null); e.Handled = true; return;
                case Key.Enter: vm.InsertNewLine(hardPageBreak: true); ResetCaretBlink(); e.Handled = true; return;
                case Key.Home: MoveCaret(new FlowPosition(0, 0), shift); e.Handled = true; return;
                case Key.End:
                    if (vm.Document.Blocks.Count == 0) { e.Handled = true; return; }
                    int lastIdx = vm.Document.Blocks.Count - 1;
                    MoveCaret(new FlowPosition(lastIdx, vm.Document.Blocks[lastIdx].GetPlainText().Length), shift);
                    e.Handled = true; return;
                case Key.Left: MoveByWord(-1, shift); e.Handled = true; return;
                case Key.Right: MoveByWord(1, shift); e.Handled = true; return;
            }
            return;
        }

        switch (e.Key)
        {
            case Key.Back: vm.DeleteBackward(); _preferredCaretX = -1; ResetCaretBlink(); e.Handled = true; break;
            case Key.Delete: vm.DeleteForward(); _preferredCaretX = -1; ResetCaretBlink(); e.Handled = true; break;
            case Key.Enter: vm.InsertNewLine(); _preferredCaretX = -1; ResetCaretBlink(); e.Handled = true; break;
            case Key.Tab: vm.HandleTab(shift); _preferredCaretX = -1; ResetCaretBlink(); e.Handled = true; break;
            case Key.Left: MoveHorizontal(-1, shift); e.Handled = true; break;
            case Key.Right: MoveHorizontal(1, shift); e.Handled = true; break;
            case Key.Up: MoveVertical(-1, shift); e.Handled = true; break;
            case Key.Down: MoveVertical(1, shift); e.Handled = true; break;
            case Key.Home: MoveCaret(vm.Selection.Active with { CharOffset = 0 }, shift); e.Handled = true; break;
            case Key.End: MoveCaret(vm.Selection.Active with { CharOffset = GetTextAtPosition(vm.Selection.Active).Length }, shift); e.Handled = true; break;
            case Key.PageUp: MoveVertical(-18, shift); e.Handled = true; break;
            case Key.PageDown: MoveVertical(18, shift); e.Handled = true; break;
        }
    }

    private void MoveCaret(FlowPosition target, bool extendSelection)
    {
        var vm = Workspace;
        if (vm is null) return;
        var clamped = vm.ClampPosition(target);
        var anchor = extendSelection ? vm.Selection.Anchor : clamped;
        vm.SetSelectionFromCanvas(new FlowSelection(anchor, clamped));
        if (_layout is not null)
        {
            vm.UpdatePageCounts(FlowLayoutEngine.GetPageNumberForPosition(_layout, clamped), _layout.Pages.Count);
            var rect = FlowLayoutEngine.GetCaretRect(_layout, clamped);
            if (rect != default) ScrollToRectRequested?.Invoke(rect.Inflate(24));
        }
        ResetCaretBlink();
    }

    private void MoveHorizontal(int dir, bool shift)
    {
        var vm = Workspace;
        if (vm is null || vm.Document.Blocks.Count == 0) return;
        _preferredCaretX = -1;
        var cur = vm.ClampPosition(vm.Selection.Active);
        if (dir < 0)
        {
            if (cur.CharOffset > 0) MoveCaret(cur with { CharOffset = cur.CharOffset - 1 }, shift);
            else if (cur.BlockIndex > 0)
            {
                int prev = cur.BlockIndex - 1;
                MoveCaret(new FlowPosition(prev, vm.Document.Blocks[prev].GetPlainText().Length), shift);
            }
        }
        else
        {
            int len = GetTextAtPosition(cur).Length;
            if (cur.CharOffset < len) MoveCaret(cur with { CharOffset = cur.CharOffset + 1 }, shift);
            else if (cur.BlockIndex + 1 < vm.Document.Blocks.Count)
                MoveCaret(new FlowPosition(cur.BlockIndex + 1, 0), shift);
        }
    }

    private void MoveByWord(int dir, bool shift)
    {
        var vm = Workspace;
        if (vm is null || vm.Document.Blocks.Count == 0) return;
        var cur = vm.ClampPosition(vm.Selection.Active);
        string text = GetTextAtPosition(cur);
        int off = Math.Clamp(cur.CharOffset, 0, text.Length);
        if (dir < 0)
        {
            while (off > 0 && char.IsWhiteSpace(text[off - 1])) off--;
            while (off > 0 && !char.IsWhiteSpace(text[off - 1])) off--;
            if (off == cur.CharOffset && cur.BlockIndex > 0) { MoveHorizontal(-1, shift); return; }
        }
        else
        {
            while (off < text.Length && !char.IsWhiteSpace(text[off])) off++;
            while (off < text.Length && char.IsWhiteSpace(text[off])) off++;
            if (off == cur.CharOffset && cur.BlockIndex + 1 < vm.Document.Blocks.Count) { MoveHorizontal(1, shift); return; }
        }
        MoveCaret(cur with { CharOffset = off }, shift);
    }

    private void MoveVertical(int lines, bool shift)
    {
        var vm = Workspace;
        if (vm is null || _layout is null) return;
        var caret = FlowLayoutEngine.GetCaretRect(_layout, vm.Selection.Active);
        if (caret == default) return;
        if (_preferredCaretX < 0) _preferredCaretX = caret.X;
        double targetY = caret.Center.Y + lines * Math.Max(16, caret.Height);
        var hit = FlowLayoutEngine.HitTestPoint(_layout, new Avalonia.Point(_preferredCaretX, Math.Max(24, targetY)));
        MoveCaret(hit, shift);
    }
}
