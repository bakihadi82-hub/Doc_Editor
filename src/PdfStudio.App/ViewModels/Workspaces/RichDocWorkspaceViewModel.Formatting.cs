using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public sealed partial class RichDocWorkspaceViewModel
{
    public IReadOnlyList<string> AvailableFonts { get; } =
        ["Calibri", "Aptos", "Segoe UI", "Arial", "Georgia", "Times New Roman", "Verdana", "Tahoma", "Cascadia Mono", "Consolas"];

    public IReadOnlyList<double> AvailableFontSizes { get; } =
        [8, 9, 10, 10.5, 11, 12, 14, 16, 18, 20, 22, 24, 28, 32, 36, 48, 72];

    public IReadOnlyList<string> TextColorSwatches { get; } =
        ["#1F1F1F", "#5C5C5C", "#185ABD", "#0F766E", "#107C41", "#B72B2B", "#C2410C", "#6B21A8"];

    public IReadOnlyList<string> HighlightColorSwatches { get; } =
        ["#FFF59D", "#A5D6A7", "#80DEEA", "#90CAF9", "#F48FB1", "#EF9A9A", "#E5E7EB", "NONE"];

    private FlowParagraphBlock? ActiveParagraph => SelectedBlock?.BackingParagraph;
    private FlowRun? SampleRun
    {
        get
        {
            if (ActiveParagraph is not { } p) return null;
            if (!Selection.IsEmpty && Selection.Start.BlockIndex == Selection.End.BlockIndex && !Selection.Start.IsInTable)
                return p.GetRunAtOffset(Selection.Start.CharOffset + 1);
            if (SelectedBlock?.SelectionLength > 0)
                return p.GetRunAtOffset(SelectedBlock.SelectionStart + 1);
            return p.GetRunAtOffset(Selection.Active.CharOffset);
        }
    }

    public string ActiveFontFamily
    {
        get => SampleRun?.FontFamily ?? Document.StyleSheet.Resolve(ActiveParagraph?.StyleId).FontFamily ?? "Calibri";
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            ApplyInlineFormat(r => r.FontFamily = value);
        }
    }

    public double ActiveFontSizePt
    {
        get => SampleRun?.FontSizePt ?? Document.StyleSheet.Resolve(ActiveParagraph?.StyleId).FontSizePt;
        set
        {
            double clamped = Math.Clamp(value, 6, 96);
            ApplyInlineFormat(r => r.FontSizePt = clamped);
        }
    }

    public bool IsBoldActive => SampleRun?.IsBold == true || (SampleRun is null && SelectedBlock?.IsBold == true);
    public bool IsItalicActive => SampleRun?.IsItalic == true;
    public bool IsUnderlineActive => SampleRun?.IsUnderline == true;
    public bool IsStrikethroughActive => SampleRun?.IsStrikethrough == true;
    public bool IsSuperscriptActive => SampleRun?.IsSuperscript == true;
    public bool IsSubscriptActive => SampleRun?.IsSubscript == true;
    public string ActiveTextColorHex => SampleRun?.ForegroundHex ?? Document.StyleSheet.Resolve(ActiveParagraph?.StyleId).ForegroundHex;
    public string ActiveHighlightHex => SampleRun?.HighlightHex ?? string.Empty;

    public FlowTextAlignment ActiveAlignment => ActiveParagraph?.Alignment ?? FlowTextAlignment.Left;
    public bool IsAlignLeft => ActiveAlignment == FlowTextAlignment.Left;
    public bool IsAlignCenter => ActiveAlignment == FlowTextAlignment.Center;
    public bool IsAlignRight => ActiveAlignment == FlowTextAlignment.Right;
    public bool IsAlignJustify => ActiveAlignment == FlowTextAlignment.Justify;
    public double ActiveLineSpacing => ActiveParagraph?.LineSpacing ?? 1.15;

    public string ActiveStyleId => ActiveParagraph?.StyleId ?? FlowStyleIds.Normal;
    public bool IsHeadingActive => FlowStyleIds.IsHeading(ActiveStyleId);
    public bool IsBulletActive => ActiveParagraph?.ListKind == FlowListKind.Bullet;
    public bool IsNumberedActive => ActiveParagraph?.ListKind == FlowListKind.Numbered;
    public bool IsTableSelected => SelectedBlock?.BackingBlock is FlowTableBlock;
    public string HeadingLabel => ActiveStyleId switch
    {
        FlowStyleIds.Heading1 => "H1",
        FlowStyleIds.Heading2 => "H2",
        FlowStyleIds.Heading3 => "H3",
        FlowStyleIds.Title => "Title",
        FlowStyleIds.Quote => "Quote",
        FlowStyleIds.Code => "Code",
        _ => "Body"
    };

    public bool IsNormalMargins => Document.PageSettings.MarginPreset == PageMarginPreset.Normal;
    public bool IsNarrowMargins => Document.PageSettings.MarginPreset == PageMarginPreset.Narrow;
    public bool IsWideMargins => Document.PageSettings.MarginPreset == PageMarginPreset.Wide;
    public bool IsPortrait => Document.PageSettings.Orientation == PageOrientation.Portrait;
    public bool IsLandscape => Document.PageSettings.Orientation == PageOrientation.Landscape;
    public bool IsLetterPaper => Document.PageSettings.PaperSize == PaperSizePreset.Letter;
    public bool IsA4Paper => Document.PageSettings.PaperSize == PaperSizePreset.A4;
    public bool IsLegalPaper => Document.PageSettings.PaperSize == PaperSizePreset.Legal;

    public string HeaderText
    {
        get => Document.PageSettings.HeaderText;
        set
        {
            if (string.Equals(Document.PageSettings.HeaderText, value, StringComparison.Ordinal)) return;
            RecordUndo(FlowTransactionKind.PageSettingsMutation, Selection.Active, true);
            Document.PageSettings.HeaderText = value ?? string.Empty;
            OnPropertyChanged();
            CommitMutation(skipSpellCheck: true);
        }
    }

    public string FooterText
    {
        get => Document.PageSettings.FooterText;
        set
        {
            if (string.Equals(Document.PageSettings.FooterText, value, StringComparison.Ordinal)) return;
            RecordUndo(FlowTransactionKind.PageSettingsMutation, Selection.Active, true);
            Document.PageSettings.FooterText = value ?? string.Empty;
            OnPropertyChanged();
            CommitMutation(skipSpellCheck: true);
        }
    }

    public bool ShowPageNumbers
    {
        get => Document.PageSettings.ShowPageNumbers;
        set
        {
            if (Document.PageSettings.ShowPageNumbers == value) return;
            RecordUndo(FlowTransactionKind.PageSettingsMutation, Selection.Active, true);
            Document.PageSettings.ShowPageNumbers = value;
            OnPropertyChanged();
            CommitMutation(skipSpellCheck: true);
        }
    }

    [RelayCommand] private void ToggleBold() => ApplyInlineToggle(r => r.IsBold, (r, v) => r.IsBold = v);
    [RelayCommand] private void ToggleItalic() => ApplyInlineToggle(r => r.IsItalic, (r, v) => r.IsItalic = v);
    [RelayCommand] private void ToggleUnderline() => ApplyInlineToggle(r => r.IsUnderline, (r, v) => r.IsUnderline = v);
    [RelayCommand] private void ToggleStrikethrough() => ApplyInlineToggle(r => r.IsStrikethrough, (r, v) => r.IsStrikethrough = v);
    [RelayCommand] private void ToggleSuperscript() => ApplyInlineToggle(r => r.IsSuperscript, (r, v) => { r.IsSuperscript = v; if (v) r.IsSubscript = false; });
    [RelayCommand] private void ToggleSubscript() => ApplyInlineToggle(r => r.IsSubscript, (r, v) => { r.IsSubscript = v; if (v) r.IsSuperscript = false; });

    [RelayCommand]
    private void GrowFontSize()
    {
        double cur = ActiveFontSizePt;
        double next = AvailableFontSizes.FirstOrDefault(s => s > cur + 0.1);
        ActiveFontSizePt = next > 0 ? next : Math.Min(96, cur + 2);
    }

    [RelayCommand]
    private void ShrinkFontSize()
    {
        double cur = ActiveFontSizePt;
        double prev = AvailableFontSizes.LastOrDefault(s => s < cur - 0.1);
        ActiveFontSizePt = prev > 0 ? prev : Math.Max(6, cur - 1);
    }

    [RelayCommand]
    private void ApplyTextColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return;
        ApplyInlineFormat(r => r.ForegroundHex = hex);
    }

    [RelayCommand]
    private void ApplyHighlightColor(string? hex)
    {
        string? normalized = string.IsNullOrWhiteSpace(hex) || string.Equals(hex, "NONE", StringComparison.OrdinalIgnoreCase) ? null : hex;
        ApplyInlineFormat(r => r.HighlightHex = normalized);
    }

    [RelayCommand]
    private void SetAlignment(string? align)
    {
        if (!Enum.TryParse<FlowTextAlignment>(align, true, out var target)) return;
        MutateSelectedParagraphs(p => p.Alignment = target);
    }

    [RelayCommand]
    private void SetLineSpacing(string? spacingStr)
    {
        if (!double.TryParse(spacingStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)) return;
        MutateSelectedParagraphs(p => p.LineSpacing = Math.Clamp(val, 1.0, 3.0));
    }

    [RelayCommand]
    private void ToggleBulletList()
    {
        bool turnOff = ActiveParagraph?.ListKind == FlowListKind.Bullet;
        MutateSelectedParagraphs(p =>
        {
            p.ListKind = turnOff ? FlowListKind.None : FlowListKind.Bullet;
            if (p.ListKind == FlowListKind.None) p.ListLevel = 0;
        });
    }

    [RelayCommand]
    private void ToggleNumberedList()
    {
        bool turnOff = ActiveParagraph?.ListKind == FlowListKind.Numbered;
        MutateSelectedParagraphs(p =>
        {
            p.ListKind = turnOff ? FlowListKind.None : FlowListKind.Numbered;
            if (p.ListKind == FlowListKind.None) p.ListLevel = 0;
        });
    }

    [RelayCommand]
    private void IncreaseIndent() => MutateSelectedParagraphs(p =>
    {
        if (p.ListKind != FlowListKind.None) p.ListLevel = Math.Min(5, p.ListLevel + 1);
        else p.LeftIndentPt = Math.Min(216, p.LeftIndentPt + 18);
    });

    [RelayCommand]
    private void DecreaseIndent() => MutateSelectedParagraphs(p =>
    {
        if (p.ListKind != FlowListKind.None && p.ListLevel > 0) p.ListLevel--;
        else if (p.ListKind != FlowListKind.None) p.ListKind = FlowListKind.None;
        else p.LeftIndentPt = Math.Max(0, p.LeftIndentPt - 18);
    });

    [RelayCommand]
    private void ApplyStyle(string? styleId)
    {
        if (IsReadOnly) return;
        string norm = FlowStyleIds.Normalize(styleId);
        var style = Document.StyleSheet.Resolve(norm);
        MutateSelectedParagraphs(p =>
        {
            p.StyleId = norm;
            p.SpaceBeforePt = style.SpaceBeforePt;
            p.SpaceAfterPt = style.SpaceAfterPt;
            p.LineSpacing = style.LineSpacing;
            p.KeepWithNext = style.KeepWithNext;
            p.ShadingHex = style.ShadingHex;
            if (style.IsBold) p.ApplyFormat(0, 0, r => r.IsBold = true);
        });
    }

    [RelayCommand]
    private void CycleHeading()
    {
        string next = ActiveStyleId switch
        {
            FlowStyleIds.Normal => FlowStyleIds.Heading1,
            FlowStyleIds.Heading1 => FlowStyleIds.Heading2,
            FlowStyleIds.Heading2 => FlowStyleIds.Heading3,
            _ => FlowStyleIds.Normal
        };
        ApplyStyle(next);
    }

    [RelayCommand]
    private void SetMarginPreset(string? presetName)
    {
        if (IsReadOnly) return;
        if (!Enum.TryParse<PageMarginPreset>(presetName, true, out var preset)) return;
        RecordUndo(FlowTransactionKind.PageSettingsMutation, Selection.Active, true);
        Document.PageSettings.ApplyMarginPreset(preset);
        NotifyPageSetupFlags();
        CommitMutation(skipSpellCheck: true);
    }

    [RelayCommand]
    private void SetPageOrientation(string? orientName)
    {
        if (IsReadOnly) return;
        if (!Enum.TryParse<PageOrientation>(orientName, true, out var orient)) return;
        RecordUndo(FlowTransactionKind.PageSettingsMutation, Selection.Active, true);
        Document.PageSettings.Orientation = orient;
        NotifyPageSetupFlags();
        CommitMutation(skipSpellCheck: true);
    }

    [RelayCommand]
    private void SetPageSize(string? sizeName)
    {
        if (IsReadOnly) return;
        if (!Enum.TryParse<PaperSizePreset>(sizeName, true, out var size)) return;
        RecordUndo(FlowTransactionKind.PageSettingsMutation, Selection.Active, true);
        Document.PageSettings.ApplyPaperSize(size);
        NotifyPageSetupFlags();
        CommitMutation(skipSpellCheck: true);
    }

    [RelayCommand]
    private void AddParagraphAfter()
    {
        if (IsReadOnly) return;
        RecordUndo(FlowTransactionKind.ParagraphMutation, Selection.Active, true);
        int idx = SelectedBlock is not null ? Math.Clamp(Blocks.IndexOf(SelectedBlock) + 1, 0, Document.Blocks.Count) : Document.Blocks.Count;
        var kind = ActiveParagraph?.ListKind ?? FlowListKind.None;
        Document.Blocks.Insert(idx, new FlowParagraphBlock { ListKind = kind, ListLevel = ActiveParagraph?.ListLevel ?? 0 });
        RebuildBlockAdapters();
        var np = new FlowPosition(idx, 0);
        Selection = new FlowSelection(np, np);
        CommitMutation(skipSpellCheck: true);
    }

    [RelayCommand]
    private void InsertTable()
    {
        if (IsReadOnly) return;
        RecordUndo(FlowTransactionKind.TableMutation, Selection.Active, true);
        int idx = SelectedBlock is not null ? Math.Clamp(Blocks.IndexOf(SelectedBlock) + 1, 0, Document.Blocks.Count) : Document.Blocks.Count;
        var tbl = new FlowTableBlock
        {
            Rows =
            [
                new FlowTableRow { Cells = [new() { Text = "Column 1", ShadingHex = "#F3F4F6" }, new() { Text = "Column 2", ShadingHex = "#F3F4F6" }, new() { Text = "Column 3", ShadingHex = "#F3F4F6" }] },
                new FlowTableRow { Cells = [new(), new(), new()] }
            ]
        };
        Document.Blocks.Insert(idx, tbl);
        RebuildBlockAdapters();
        var np = new FlowPosition(idx, 0, 0, 0);
        Selection = new FlowSelection(np, np);
        CommitMutation();
    }

    [RelayCommand]
    private void AddTableRow()
    {
        if (IsReadOnly) return;
        if (SelectedBlock?.BackingTable is not { } tbl) return;
        RecordUndo(FlowTransactionKind.TableMutation, Selection.Active, true);
        int cols = Math.Max(1, tbl.ColumnCount);
        var row = new FlowTableRow();
        for (int i = 0; i < cols; i++) row.Cells.Add(new FlowTableCell());
        tbl.Rows.Add(row);
        tbl.BumpRevision();
        SyncSingleBlockAdapter(Blocks.IndexOf(SelectedBlock));
        CommitMutation(skipSpellCheck: true);
    }

    [RelayCommand]
    private void DeleteTableRow()
    {
        if (IsReadOnly) return;
        if (SelectedBlock?.BackingTable is not { } tbl || tbl.Rows.Count <= 1) return;
        RecordUndo(FlowTransactionKind.TableMutation, Selection.Active, true);
        int rIdx = Selection.Active.IsInTable ? Math.Clamp(Selection.Active.TableRow, 0, tbl.Rows.Count - 1) : tbl.Rows.Count - 1;
        tbl.Rows.RemoveAt(rIdx);
        tbl.BumpRevision();
        SyncSingleBlockAdapter(Blocks.IndexOf(SelectedBlock));
        Selection = new FlowSelection(ClampPosition(Selection.Active), ClampPosition(Selection.Active));
        CommitMutation();
    }

    [RelayCommand]
    private void AddTableColumn()
    {
        if (IsReadOnly) return;
        if (SelectedBlock?.BackingTable is not { } tbl) return;
        RecordUndo(FlowTransactionKind.TableMutation, Selection.Active, true);
        foreach (var r in tbl.Rows) r.Cells.Add(new FlowTableCell());
        tbl.BumpRevision();
        SyncSingleBlockAdapter(Blocks.IndexOf(SelectedBlock));
        CommitMutation(skipSpellCheck: true);
    }

    [RelayCommand]
    private void DeleteTableColumn()
    {
        if (IsReadOnly) return;
        if (SelectedBlock?.BackingTable is not { } tbl || tbl.ColumnCount <= 1) return;
        RecordUndo(FlowTransactionKind.TableMutation, Selection.Active, true);
        int cIdx = Selection.Active.IsInTable ? Math.Clamp(Selection.Active.TableCol, 0, tbl.ColumnCount - 1) : tbl.ColumnCount - 1;
        foreach (var r in tbl.Rows) { if (cIdx < r.Cells.Count) r.Cells.RemoveAt(cIdx); }
        tbl.BumpRevision();
        SyncSingleBlockAdapter(Blocks.IndexOf(SelectedBlock));
        Selection = new FlowSelection(ClampPosition(Selection.Active), ClampPosition(Selection.Active));
        CommitMutation();
    }

    [RelayCommand]
    private void SetTableCellShading(string? hex)
    {
        if (IsReadOnly) return;
        if (SelectedBlock?.BackingTable is not { } tbl) return;
        var cell = tbl.GetCell(Math.Max(0, Selection.Active.TableRow), Math.Max(0, Selection.Active.TableCol));
        if (cell is null) return;
        RecordUndo(FlowTransactionKind.TableMutation, Selection.Active, true);
        cell.ShadingHex = string.IsNullOrWhiteSpace(hex) || string.Equals(hex, "NONE", StringComparison.OrdinalIgnoreCase) ? null : hex;
        tbl.BumpRevision();
        CommitMutation(skipSpellCheck: true);
    }

    [RelayCommand]
    private void DeleteSelectedBlock()
    {
        if (IsReadOnly) return;
        if (SelectedBlock is null || Document.Blocks.Count <= 1) return;
        RecordUndo(FlowTransactionKind.ParagraphMutation, Selection.Active, true);
        int idx = Blocks.IndexOf(SelectedBlock);
        if (idx < 0) return;
        Document.Blocks.RemoveAt(idx);
        RebuildBlockAdapters();
        var np = ClampPosition(new FlowPosition(Math.Clamp(idx, 0, Document.Blocks.Count - 1), 0));
        Selection = new FlowSelection(np, np);
        CommitMutation();
    }

    private void ApplyInlineToggle(Func<FlowRun, bool> getter, Action<FlowRun, bool> setter)
    {
        if (IsReadOnly) return;
        if (ActiveParagraph is not { } p) return;
        bool useBlockSelection = Selection.IsEmpty && SelectedBlock?.SelectionLength > 0;
        if (useBlockSelection)
        {
            RecordUndo(FlowTransactionKind.FormatRange, Selection.Active, true);
            var seg = p.ExtractRuns(SelectedBlock!.SelectionStart, SelectedBlock.SelectionLength);
            bool nextVal = !(seg.Count > 0 && seg.All(getter));
            p.ApplyFormat(SelectedBlock.SelectionStart, SelectedBlock.SelectionLength, r => setter(r, nextVal));
            SyncSingleBlockAdapter(Blocks.IndexOf(SelectedBlock));
            CommitMutation(skipSpellCheck: true);
            return;
        }

        var norm = Selection.Normalized();
        bool nextState = true;
        if (!norm.IsEmpty && norm.Start.BlockIndex == norm.End.BlockIndex && !norm.Start.IsInTable)
        {
            var seg = p.ExtractRuns(norm.Start.CharOffset, norm.End.CharOffset - norm.Start.CharOffset);
            nextState = !(seg.Count > 0 && seg.All(getter));
        }
        else if (!norm.IsEmpty)
        {
            nextState = !getter(p.GetRunAtOffset(norm.Start.CharOffset));
        }
        else
        {
            nextState = !getter(p.GetRunAtOffset(norm.Active.CharOffset));
        }
        ApplyInlineFormat(r => setter(r, nextState));
    }

    private void ApplyInlineFormat(Action<FlowRun> mutator)
    {
        if (IsReadOnly) return;
        if (Document.Blocks.Count == 0) return;
        RecordUndo(FlowTransactionKind.FormatRange, Selection.Active, true);
        var norm = Selection.Normalized();
        if (norm.IsEmpty)
        {
            if (SelectedBlock?.SelectionLength > 0 && ActiveParagraph is { } ap)
                ap.ApplyFormat(SelectedBlock.SelectionStart, SelectedBlock.SelectionLength, mutator);
            else if (ActiveParagraph is { } ap2)
                ap2.ApplyFormat(0, 0, mutator);
            SyncSingleBlockAdapter(Selection.Active.BlockIndex);
        }
        else
        {
            for (int i = norm.Start.BlockIndex; i <= norm.End.BlockIndex && i < Document.Blocks.Count; i++)
            {
                if (Document.Blocks[i] is not FlowParagraphBlock p) continue;
                int a = i == norm.Start.BlockIndex ? norm.Start.CharOffset : 0;
                int b = i == norm.End.BlockIndex ? norm.End.CharOffset : p.PlainText.Length;
                p.ApplyFormat(a, Math.Max(0, b - a), mutator);
                SyncSingleBlockAdapter(i);
            }
        }
        CommitMutation(skipSpellCheck: true);
    }

    private void MutateSelectedParagraphs(Action<FlowParagraphBlock> mutator)
    {
        if (IsReadOnly || Document.Blocks.Count == 0) return;
        RecordUndo(FlowTransactionKind.ParagraphMutation, Selection.Active, true);
        var norm = Selection.Normalized();
        int a = Math.Clamp(norm.Start.BlockIndex, 0, Document.Blocks.Count - 1);
        int b = Math.Clamp(norm.End.BlockIndex, a, Document.Blocks.Count - 1);
        for (int i = a; i <= b; i++)
        {
            if (Document.Blocks[i] is FlowParagraphBlock p)
            {
                mutator(p);
                p.BumpRevision();
                SyncSingleBlockAdapter(i);
            }
        }
        CommitMutation(skipSpellCheck: true);
    }

    private void NotifyFormattingFlags()
    {
        OnPropertyChanged(nameof(ActiveFontFamily)); OnPropertyChanged(nameof(ActiveFontSizePt));
        OnPropertyChanged(nameof(IsBoldActive)); OnPropertyChanged(nameof(IsItalicActive));
        OnPropertyChanged(nameof(IsUnderlineActive)); OnPropertyChanged(nameof(IsStrikethroughActive));
        OnPropertyChanged(nameof(IsSuperscriptActive)); OnPropertyChanged(nameof(IsSubscriptActive));
        OnPropertyChanged(nameof(ActiveTextColorHex)); OnPropertyChanged(nameof(ActiveHighlightHex));
        OnPropertyChanged(nameof(ActiveAlignment)); OnPropertyChanged(nameof(IsAlignLeft));
        OnPropertyChanged(nameof(IsAlignCenter)); OnPropertyChanged(nameof(IsAlignRight));
        OnPropertyChanged(nameof(IsAlignJustify)); OnPropertyChanged(nameof(ActiveLineSpacing));
        OnPropertyChanged(nameof(ActiveStyleId)); OnPropertyChanged(nameof(IsHeadingActive));
        OnPropertyChanged(nameof(IsBulletActive)); OnPropertyChanged(nameof(IsNumberedActive));
        OnPropertyChanged(nameof(IsTableSelected)); OnPropertyChanged(nameof(HeadingLabel));
    }

    private void NotifyPageSetupFlags()
    {
        OnPropertyChanged(nameof(IsNormalMargins)); OnPropertyChanged(nameof(IsNarrowMargins));
        OnPropertyChanged(nameof(IsWideMargins)); OnPropertyChanged(nameof(IsPortrait));
        OnPropertyChanged(nameof(IsLandscape)); OnPropertyChanged(nameof(IsLetterPaper));
        OnPropertyChanged(nameof(IsA4Paper)); OnPropertyChanged(nameof(IsLegalPaper));
    }
}
