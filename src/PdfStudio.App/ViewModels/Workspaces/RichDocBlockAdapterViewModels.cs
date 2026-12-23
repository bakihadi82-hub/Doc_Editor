using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public sealed partial class RichDocTableCellViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private readonly FlowTableCell _cell;
    private bool _syncing;

    [ObservableProperty]
    private string _text;

    public FlowTableCell BackingCell => _cell;

    public RichDocTableCellViewModel(FlowTableCell cell, Action onChanged)
    {
        _cell = cell;
        _text = cell.Text;
        _onChanged = onChanged;
    }

    public void SyncFromCell()
    {
        _syncing = true;
        try { Text = _cell.Text; }
        finally { _syncing = false; }
    }

    partial void OnTextChanged(string value)
    {
        if (_syncing) return;
        _cell.Text = value;
        _onChanged();
    }
}

public sealed class RichDocTableRowViewModel
{
    public ObservableCollection<RichDocTableCellViewModel> Cells { get; } = [];
}

/// <summary>
/// Thin ViewModel adapter backed directly by a <see cref="FlowBlock"/> inside the document DOM.
/// Preserves existing API compatibility for tests and shell outline/search bindings.
/// </summary>
public sealed partial class RichDocBlockViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private readonly FlowBlock _backingBlock;
    private bool _syncing;

    public Guid Id => _backingBlock.Id;
    public FlowBlock BackingBlock => _backingBlock;
    public FlowParagraphBlock? BackingParagraph => _backingBlock as FlowParagraphBlock;
    public FlowTableBlock? BackingTable => _backingBlock as FlowTableBlock;

    [ObservableProperty] private RichDocBlockKind _kind;
    [ObservableProperty] private string _text = string.Empty;
    [ObservableProperty] private bool _isBold;
    [ObservableProperty] private bool _isItalic;
    [ObservableProperty] private bool _isUnderline;
    [ObservableProperty] private int _selectionStart;
    [ObservableProperty] private int _selectionLength;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private int _listNumber = 1;

    public ObservableCollection<RichDocTableRowViewModel> TableRows { get; } = [];

    public IReadOnlyList<RichDocRun> Runs => BackingParagraph is { } p
        ? p.Runs.Select(r => new RichDocRun
        {
            Text = r.Text,
            IsBold = r.IsBold,
            IsItalic = r.IsItalic,
            IsUnderline = r.IsUnderline,
            HyperlinkUri = r.HyperlinkUri,
            OriginalRunPropertiesXml = r.OriginalRunPropertiesXml
        }).ToList()
        : [];

    public bool HasMixedFormatting => BackingParagraph is { } p && p.Runs.Count > 1;
    public bool HasEmbeddedNonTextElements => _backingBlock.HasEmbeddedNonTextElements;
    public bool IsTextBlock => _backingBlock is FlowParagraphBlock;
    public bool IsTableBlock => _backingBlock is FlowTableBlock;
    public bool IsBullet => BackingParagraph?.ListKind == FlowListKind.Bullet;
    public bool IsNumbered => BackingParagraph?.ListKind == FlowListKind.Numbered;

    public string ListPrefix => Kind switch
    {
        RichDocBlockKind.BulletItem => "•",
        RichDocBlockKind.NumberedItem => $"{ListNumber}.",
        _ => string.Empty
    };

    public double BlockFontSize => Kind switch
    {
        RichDocBlockKind.Heading1 => 24,
        RichDocBlockKind.Heading2 => 19,
        RichDocBlockKind.Heading3 => 15.5,
        _ => 13.5
    };

    public FontWeight BlockFontWeight =>
        (IsBold || Kind is RichDocBlockKind.Heading1 or RichDocBlockKind.Heading2 or RichDocBlockKind.Heading3)
            ? FontWeight.Bold
            : FontWeight.Normal;

    public FontStyle BlockFontStyle => IsItalic ? FontStyle.Italic : FontStyle.Normal;
    public TextDecorationCollection? BlockTextDecorations => IsUnderline ? TextDecorations.Underline : null;
    public Thickness BlockMargin => new(0, 2, 0, 4);

    public RichDocBlockViewModel(FlowBlock backingBlock, Action onChanged)
    {
        _backingBlock = backingBlock;
        _onChanged = onChanged;
        SyncFromBacking();
    }

    public void SyncFromBacking()
    {
        _syncing = true;
        try
        {
            if (_backingBlock is FlowTableBlock table)
            {
                Kind = RichDocBlockKind.Table;
                Text = string.Empty;
                IsBold = IsItalic = IsUnderline = false;
                TableRows.Clear();
                foreach (var row in table.Rows)
                {
                    var rvm = new RichDocTableRowViewModel();
                    foreach (var cell in row.Cells)
                        rvm.Cells.Add(new RichDocTableCellViewModel(cell, _onChanged));
                    TableRows.Add(rvm);
                }
            }
            else if (_backingBlock is FlowParagraphBlock p)
            {
                Kind = p.ListKind == FlowListKind.Bullet ? RichDocBlockKind.BulletItem
                    : p.ListKind == FlowListKind.Numbered ? RichDocBlockKind.NumberedItem
                    : p.StyleId switch
                    {
                        FlowStyleIds.Heading1 or FlowStyleIds.Title => RichDocBlockKind.Heading1,
                        FlowStyleIds.Heading2 or FlowStyleIds.Subtitle => RichDocBlockKind.Heading2,
                        FlowStyleIds.Heading3 => RichDocBlockKind.Heading3,
                        _ => RichDocBlockKind.Paragraph
                    };
                Text = p.PlainText;
                var nonEmpty = p.Runs.Where(r => r.Text.Length > 0).ToList();
                var sample = nonEmpty.Count > 0 ? nonEmpty : p.Runs;
                IsBold = sample.Count > 0 && sample.All(r => r.IsBold);
                IsItalic = sample.Count > 0 && sample.All(r => r.IsItalic);
                IsUnderline = sample.Count > 0 && sample.All(r => r.IsUnderline);
                OnPropertyChanged(nameof(Runs));
                OnPropertyChanged(nameof(HasMixedFormatting));
            }
            else
            {
                Kind = RichDocBlockKind.Paragraph;
                Text = string.Empty;
                IsBold = IsItalic = IsUnderline = false;
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    partial void OnKindChanged(RichDocBlockKind value)
    {
        if (!_syncing && _backingBlock is FlowParagraphBlock p)
        {
            p.ListKind = value switch
            {
                RichDocBlockKind.BulletItem => FlowListKind.Bullet,
                RichDocBlockKind.NumberedItem => FlowListKind.Numbered,
                _ => FlowListKind.None
            };
            p.StyleId = value switch
            {
                RichDocBlockKind.Heading1 => FlowStyleIds.Heading1,
                RichDocBlockKind.Heading2 => FlowStyleIds.Heading2,
                RichDocBlockKind.Heading3 => FlowStyleIds.Heading3,
                _ => FlowStyleIds.Normal
            };
            _onChanged();
        }
        OnPropertyChanged(nameof(IsTextBlock));
        OnPropertyChanged(nameof(IsTableBlock));
        OnPropertyChanged(nameof(IsBullet));
        OnPropertyChanged(nameof(IsNumbered));
        OnPropertyChanged(nameof(ListPrefix));
        OnPropertyChanged(nameof(BlockFontSize));
        OnPropertyChanged(nameof(BlockFontWeight));
    }

    partial void OnTextChanged(string value)
    {
        if (_syncing || _backingBlock is not FlowParagraphBlock p) return;
        p.PlainText = value;
        SyncFromBacking();
        _onChanged();
    }

    partial void OnIsBoldChanged(bool value)
    {
        if (!_syncing && _backingBlock is FlowParagraphBlock p)
        {
            p.ApplyFormat(0, 0, r => r.IsBold = value);
            _onChanged();
        }
        OnPropertyChanged(nameof(BlockFontWeight));
        OnPropertyChanged(nameof(Runs));
        OnPropertyChanged(nameof(HasMixedFormatting));
    }

    partial void OnIsItalicChanged(bool value)
    {
        if (!_syncing && _backingBlock is FlowParagraphBlock p)
        {
            p.ApplyFormat(0, 0, r => r.IsItalic = value);
            _onChanged();
        }
        OnPropertyChanged(nameof(BlockFontStyle));
        OnPropertyChanged(nameof(Runs));
        OnPropertyChanged(nameof(HasMixedFormatting));
    }

    partial void OnIsUnderlineChanged(bool value)
    {
        if (!_syncing && _backingBlock is FlowParagraphBlock p)
        {
            p.ApplyFormat(0, 0, r => r.IsUnderline = value);
            _onChanged();
        }
        OnPropertyChanged(nameof(BlockTextDecorations));
        OnPropertyChanged(nameof(Runs));
        OnPropertyChanged(nameof(HasMixedFormatting));
    }

    partial void OnListNumberChanged(int value) => OnPropertyChanged(nameof(ListPrefix));

    public void ToggleInlineFormatting(bool bold = false, bool italic = false, bool underline = false)
    {
        if (_backingBlock is not FlowParagraphBlock p) return;
        if (SelectionLength > 0)
        {
            var selected = p.ExtractRuns(SelectionStart, SelectionLength);
            if (bold)
            {
                bool target = !(selected.Count > 0 && selected.All(r => r.IsBold));
                p.ApplyFormat(SelectionStart, SelectionLength, r => r.IsBold = target);
            }
            if (italic)
            {
                bool target = !(selected.Count > 0 && selected.All(r => r.IsItalic));
                p.ApplyFormat(SelectionStart, SelectionLength, r => r.IsItalic = target);
            }
            if (underline)
            {
                bool target = !(selected.Count > 0 && selected.All(r => r.IsUnderline));
                p.ApplyFormat(SelectionStart, SelectionLength, r => r.IsUnderline = target);
            }
            SyncFromBacking();
            _onChanged();
            return;
        }

        if (bold) IsBold = !IsBold;
        if (italic) IsItalic = !IsItalic;
        if (underline) IsUnderline = !IsUnderline;
    }
}
