using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using PdfStudio.App.ViewModels;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.Views.Editors;

public partial class SpreadsheetEditorView : UserControl
{
    private SpreadsheetWorkspaceViewModel? _vm;
    private SpreadsheetWorkbookData? _pendingEditSnapshot;
    private TextBox? _activeEditingTextBox;
    private int _pendingEditRow = -1;
    private int _pendingEditCol = -1;
    private string? _pendingEditOriginalValue;

    public SpreadsheetEditorView()
    {
        InitializeComponent();
        SheetGrid.LoadingRow += OnLoadingRow;
        SheetGrid.BeginningEdit += OnBeginningEdit;
        SheetGrid.CellEditEnded += OnCellEditEnded;
        SheetGrid.Sorting += OnGridSorting;
        SheetGrid.CurrentCellChanged += OnCurrentCellChanged;
        SheetGrid.KeyDown += OnGridKeyDown;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.RequestRebuildColumns -= RebuildColumns;
            _vm.RequestRefreshGridStyles -= RefreshStyles;
            _vm.RequestScrollToCell -= ScrollToCell;
            _vm.RequestBeginCellEdit -= BeginCellEdit;
        }

        base.OnDataContextChanged(e);

        _vm = DataContext as SpreadsheetWorkspaceViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.RequestRebuildColumns += RebuildColumns;
            _vm.RequestRefreshGridStyles += RefreshStyles;
            _vm.RequestScrollToCell += ScrollToCell;
            _vm.RequestBeginCellEdit += BeginCellEdit;
            RebuildColumns();
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SpreadsheetWorkspaceViewModel.ActiveSheet))
        {
            RebuildColumns();
        }
    }

    private void RefreshStyles()
    {
        if (_vm?.ActiveSheet is null) return;
        int prevRow = SheetGrid.SelectedIndex;
        int prevCol = SheetGrid.CurrentColumn is not null ? SheetGrid.Columns.IndexOf(SheetGrid.CurrentColumn) : 0;
        RebuildColumns();
        if (prevRow >= 0 && prevRow < _vm.ActiveSheet.Rows.Count)
        {
            SheetGrid.SelectedIndex = prevRow;
            if (prevCol >= 0 && prevCol < SheetGrid.Columns.Count)
                SheetGrid.CurrentColumn = SheetGrid.Columns[prevCol];
        }
    }

    private void RebuildColumns()
    {
        SheetGrid.Columns.Clear();
        if (_vm?.ActiveSheet is null) return;

        int colCount = Math.Max(1, _vm.ActiveSheet.ColumnCount);
        for (int i = 0; i < colCount; i++)
        {
            int colIdx = i;
            double widthPx = _vm.ActiveSheet.GetColumnWidthPixels(colIdx) ?? 120;
            var col = new DataGridTemplateColumn
            {
                Header = SpreadsheetService.GetColumnLabel(colIdx),
                Width = new DataGridLength(widthPx),
                MinWidth = 60,
                IsReadOnly = _vm.IsReadOnly,
                CellTemplate = new FuncDataTemplate<SpreadsheetRowViewModel>((row, _) => BuildCellVisual(row, colIdx)),
                CellEditingTemplate = new FuncDataTemplate<SpreadsheetRowViewModel>((row, _) => BuildCellEditor(row, colIdx))
            };
            SheetGrid.Columns.Add(col);
        }
    }

    private Control BuildCellVisual(SpreadsheetRowViewModel? row, int colIdx)
    {
        var border = new Border { Padding = new Thickness(6, 2), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        var tb = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        void SyncCell()
        {
            if (row is null) { tb.Text = string.Empty; return; }
            tb.Text = row[colIdx];
            var meta = row.GetMetadata(colIdx);
            tb.FontWeight = meta?.IsBold == true ? FontWeight.Bold : FontWeight.Normal;
            tb.FontStyle = meta?.IsItalic == true ? FontStyle.Italic : FontStyle.Normal;
            tb.TextAlignment = meta?.HorizontalAlignment?.ToLowerInvariant() switch
            {
                "center" => TextAlignment.Center,
                "right" => TextAlignment.Right,
                _ => TextAlignment.Left
            };
            if (!string.IsNullOrWhiteSpace(meta?.FillHex) && Color.TryParse(meta.FillHex, out var bg))
                border.Background = new SolidColorBrush(bg);
            else
                border.Background = Brushes.Transparent;

            if (!string.IsNullOrWhiteSpace(meta?.FontColorHex) && Color.TryParse(meta.FontColorHex, out var fg))
                tb.Foreground = new SolidColorBrush(fg);
            else if (this.TryFindResource("M3OnSurfaceBrush", ActualThemeVariant, out var m3Res) && m3Res is IBrush m3Fg)
                tb.Foreground = m3Fg;
            else if (this.TryFindResource("TextPrimaryBrush", ActualThemeVariant, out var res) && res is IBrush themeFg)
                tb.Foreground = themeFg;
        }

        PropertyChangedEventHandler rowHandler = (_, _) => SyncCell();
        Action<PdfStudio.App.Themes.ThemePreset> themeHandler = _ => SyncCell();

        border.AttachedToVisualTree += (_, _) =>
        {
            if (row is not null)
            {
                row.PropertyChanged -= rowHandler;
                row.PropertyChanged += rowHandler;
            }
            PdfStudio.App.Themes.ThemeManager.ThemeChanged -= themeHandler;
            PdfStudio.App.Themes.ThemeManager.ThemeChanged += themeHandler;
            SyncCell();
        };

        border.DetachedFromVisualTree += (_, _) =>
        {
            if (row is not null)
            {
                row.PropertyChanged -= rowHandler;
            }
            PdfStudio.App.Themes.ThemeManager.ThemeChanged -= themeHandler;
        };

        SyncCell();
        border.Child = tb;
        return border;
    }

    private Control BuildCellEditor(SpreadsheetRowViewModel? row, int colIdx)
    {
        var meta = row?.GetMetadata(colIdx);
        string initial = !string.IsNullOrWhiteSpace(meta?.FormulaText)
            ? "=" + meta.FormulaText
            : row?[colIdx] ?? string.Empty;

        var box = new TextBox
        {
            Text = initial,
            FontSize = 12,
            Padding = new Thickness(4, 1),
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        box.Tag = initial;
        _activeEditingTextBox = box;
        return box;
    }

    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        e.Row.Header = (e.Row.Index + 1).ToString();
    }

    private void OnBeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (_vm?.ActiveSheet is null || _vm.IsReadOnly) { e.Cancel = true; return; }
        int rowIdx = e.Row.Index;
        int colIdx = SheetGrid.Columns.IndexOf(e.Column);
        _pendingEditRow = rowIdx;
        _pendingEditCol = colIdx;
        if (rowIdx >= 0 && rowIdx < _vm.ActiveSheet.Rows.Count && colIdx >= 0)
        {
            var meta = _vm.ActiveSheet.Rows[rowIdx].GetMetadata(colIdx);
            _pendingEditOriginalValue = !string.IsNullOrWhiteSpace(meta?.FormulaText)
                ? "=" + meta.FormulaText
                : _vm.ActiveSheet.Rows[rowIdx][colIdx];
        }
        _pendingEditSnapshot = _vm.BuildWorkbookData();
    }

    private void OnCellEditEnded(object? sender, DataGridCellEditEndedEventArgs e)
    {
        var snapshot = _pendingEditSnapshot;
        var editingBox = _activeEditingTextBox;
        int rowIdx = _pendingEditRow;
        int colIdx = _pendingEditCol;
        string? origVal = _pendingEditOriginalValue;
        _pendingEditSnapshot = null;
        _activeEditingTextBox = null;
        _pendingEditRow = -1;
        _pendingEditCol = -1;
        _pendingEditOriginalValue = null;

        if (_vm?.ActiveSheet is null || snapshot is null || e.EditAction != DataGridEditAction.Commit)
            return;

        string? editedText = editingBox is not null
            ? editingBox.Text ?? string.Empty
            : (rowIdx >= 0 && rowIdx < _vm.ActiveSheet.Rows.Count && colIdx >= 0
                ? _vm.ActiveSheet.Rows[rowIdx][colIdx]
                : null);

        if (editedText is not null && !string.Equals(origVal, editedText, StringComparison.Ordinal))
        {
            _vm.ApplyCellInput(rowIdx, colIdx, editedText, snapshot);
        }
    }

    private void FormulaBar_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (e.Key == Key.Enter)
        {
            _vm.CommitFormulaBar();
            SheetGrid.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _vm.CancelFormulaBar();
            SheetGrid.Focus();
            e.Handled = true;
        }
    }

    private void OnGridSorting(object? sender, DataGridColumnEventArgs e)
    {
        e.Handled = true;
        int colIdx = SheetGrid.Columns.IndexOf(e.Column);
        if (colIdx >= 0)
            _vm?.SortColumnByHeader(colIdx);
    }

    private void OnCurrentCellChanged(object? sender, EventArgs e)
    {
        if (_vm?.ActiveSheet is null) return;
        int rowIdx = SheetGrid.SelectedIndex;
        int colIdx = SheetGrid.CurrentColumn is not null
            ? SheetGrid.Columns.IndexOf(SheetGrid.CurrentColumn)
            : 0;
        if (rowIdx >= 0 && colIdx >= 0)
            _vm.NotifyCellSelected(rowIdx, colIdx);
    }

    private async void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (e.Key == Key.F2)
        {
            BeginCellEdit();
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.C)
        {
            try
            {
                var clip = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clip is not null)
                {
                    var transfer = new DataTransfer();
                    var item = new DataTransferItem();
                    item.SetText(_vm.CopySelectionAsTsv());
                    transfer.Add(item);
                    await clip.SetDataAsync(transfer);
                }
            }
            catch (Exception)
            {
                // Ignore transient platform clipboard access failures.
            }
            e.Handled = true;
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.V && !_vm.IsReadOnly)
        {
            try
            {
                var clip = TopLevel.GetTopLevel(this)?.Clipboard;
                if (clip is not null)
                {
                    string? text = await clip.TryGetTextAsync();
                    if (!string.IsNullOrEmpty(text))
                        _vm.PasteTsvAtActiveCell(text);
                }
            }
            catch (Exception)
            {
                // Ignore transient platform clipboard access failures.
            }
            e.Handled = true;
        }
    }

    private void BeginCellEdit()
    {
        SheetGrid.Focus();
        SheetGrid.BeginEdit();
    }

    private void ScrollToCell(int rowIndex, int colIndex)
    {
        if (_vm?.ActiveSheet is null) return;
        if (rowIndex < 0 || rowIndex >= _vm.ActiveSheet.Rows.Count) return;

        var rowItem = _vm.ActiveSheet.Rows[rowIndex];
        DataGridColumn? col = colIndex >= 0 && colIndex < SheetGrid.Columns.Count
            ? SheetGrid.Columns[colIndex]
            : null;

        SheetGrid.SelectedIndex = rowIndex;
        if (col is not null)
            SheetGrid.CurrentColumn = col;
        SheetGrid.ScrollIntoView(rowItem, col);
    }
}
