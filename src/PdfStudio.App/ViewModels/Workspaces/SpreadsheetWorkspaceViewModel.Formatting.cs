using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.ViewModels;

public sealed partial class SpreadsheetWorkspaceViewModel
{
    private char _detectedDelimiter = ',';
    private string _detectedEncodingName = "UTF-8";

    [ObservableProperty] private string _formulaBarText = string.Empty;
    [ObservableProperty] private string? _legacyBannerMessage;
    [ObservableProperty] private int _styleVersion;

    public bool HasLegacyBanner => !string.IsNullOrWhiteSpace(LegacyBannerMessage);
    public bool CanConvertLegacyWithLibreOffice =>
        HasLegacyBanner &&
        OriginalFilePath.EndsWith(".xls", StringComparison.OrdinalIgnoreCase) &&
        LegacyOle2Detector.FindLibreOfficeExecutable() is not null;

    public string ActiveCellReference =>
        SelectedRowIndex >= 0
            ? SpreadsheetService.GetCellReference(SelectedRowIndex, Math.Max(0, SelectedColumnIndex))
            : "A1";

    public bool FreezeTopRow => ActiveSheet?.FreezeTopRow == true;
    public IReadOnlyList<string> FrozenHeaderCells =>
        ActiveSheet is { Rows.Count: > 0 } sh ? sh.Rows[0].ToList() : [];

    public bool IsActiveCellBold => GetActiveCellMetadata()?.IsBold == true;
    public bool IsActiveCellItalic => GetActiveCellMetadata()?.IsItalic == true;
    public bool IsActiveCellAlignLeft => string.Equals(GetActiveCellMetadata()?.HorizontalAlignment, "Left", StringComparison.OrdinalIgnoreCase);
    public bool IsActiveCellAlignCenter => string.Equals(GetActiveCellMetadata()?.HorizontalAlignment, "Center", StringComparison.OrdinalIgnoreCase);
    public bool IsActiveCellAlignRight => string.Equals(GetActiveCellMetadata()?.HorizontalAlignment, "Right", StringComparison.OrdinalIgnoreCase);
    public string ActiveCellFormatName => GetActiveCellMetadata()?.CustomNumberFormat ?? "General";

    public event Action? RequestRefreshGridStyles;
    public event Func<string, Task>? RequestOpenConvertedFileAsync;

    partial void OnLegacyBannerMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(HasLegacyBanner));
        OnPropertyChanged(nameof(CanConvertLegacyWithLibreOffice));
    }

    private SpreadsheetCellMetadata? GetActiveCellMetadata()
    {
        if (ActiveSheet is null || SelectedRowIndex < 0 || SelectedRowIndex >= ActiveSheet.Rows.Count) return null;
        return ActiveSheet.Rows[SelectedRowIndex].GetMetadata(Math.Max(0, SelectedColumnIndex));
    }

    private SpreadsheetCellMetadata GetOrCreateActiveCellMetadata()
    {
        var row = ActiveSheet!.Rows[SelectedRowIndex];
        int col = Math.Max(0, SelectedColumnIndex);
        var meta = row.GetMetadata(col)?.Clone() ?? new SpreadsheetCellMetadata
        {
            LoadedDisplayValue = row[col],
            OriginalRawValue = row[col]
        };
        return meta;
    }

    public void SyncFormulaBarFromSelection()
    {
        OnPropertyChanged(nameof(ActiveCellReference));
        if (ActiveSheet is null || SelectedRowIndex < 0 || SelectedRowIndex >= ActiveSheet.Rows.Count)
        {
            FormulaBarText = string.Empty;
        }
        else
        {
            int col = Math.Max(0, SelectedColumnIndex);
            var meta = ActiveSheet.Rows[SelectedRowIndex].GetMetadata(col);
            FormulaBarText = !string.IsNullOrWhiteSpace(meta?.FormulaText)
                ? "=" + meta.FormulaText
                : ActiveSheet.Rows[SelectedRowIndex][col];
        }
        NotifyCellFormatFlags();
    }

    [RelayCommand]
    public void CommitFormulaBar()
    {
        if (ActiveSheet is null || SelectedRowIndex < 0 || SelectedRowIndex >= ActiveSheet.Rows.Count) return;
        ApplyCellInput(SelectedRowIndex, Math.Max(0, SelectedColumnIndex), FormulaBarText ?? string.Empty);
    }

    [RelayCommand]
    public void CancelFormulaBar() => SyncFormulaBarFromSelection();

    public void ApplyCellInput(int rowIdx, int colIdx, string input, SpreadsheetWorkbookData? preEditSnapshot = null)
    {
        if (ActiveSheet is null || rowIdx < 0 || rowIdx >= ActiveSheet.Rows.Count || colIdx < 0) return;
        if (IsReadOnly) return;

        var snapshot = preEditSnapshot ?? BuildWorkbookData();
        var row = ActiveSheet.Rows[rowIdx];
        row.EnsureColumns(colIdx + 1);
        var meta = row.GetMetadata(colIdx)?.Clone() ?? new SpreadsheetCellMetadata();

        _suppressCellEditUndo = true;
        try
        {
            if (input.StartsWith('=') && input.Length > 1)
            {
                meta.FormulaText = input[1..];
                meta.FormulaMutated = true;
                ActiveSheet.FormulaMutated = true;
                row.SetMetadata(colIdx, meta);
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(meta.FormulaText))
                {
                    meta.FormulaText = null;
                    meta.FormulaMutated = true;
                    ActiveSheet.FormulaMutated = true;
                }
                meta.OriginalRawValue = input;
                row.SetMetadata(colIdx, meta);
                string formatted = FormatNumericDisplay(input, meta.CustomNumberFormat);
                row.SetValueSilent(colIdx, formatted);
            }
        }
        finally
        {
            _suppressCellEditUndo = false;
        }

        RecalculateFormulasAndRefresh();
        _undoStack.Push(snapshot);
        _redoStack.Clear();
        IsDirty = true;
        NotifyUndoRedo();
        SyncFormulaBarFromSelection();
        UpdateMetadataBadges();
        OnPropertyChanged(nameof(FrozenHeaderCells));
    }

    public void RecalculateFormulasAndRefresh()
    {
        var wb = BuildWorkbookData();
        SpreadsheetFormulaEngine.RecalculateWorkbook(wb, onlyMissingValues: false);

        _suppressCellEditUndo = true;
        try
        {
            for (int s = 0; s < Sheets.Count && s < wb.Sheets.Count; s++)
            {
                var vmSheet = Sheets[s];
                var dataSheet = wb.Sheets[s];
                for (int r = 0; r < vmSheet.Rows.Count && r < dataSheet.Rows.Count; r++)
                {
                    for (int c = 0; c < vmSheet.ColumnCount && c < dataSheet.Rows[r].Count; c++)
                    {
                        var meta = vmSheet.Rows[r].GetMetadata(c);
                        if (string.IsNullOrWhiteSpace(meta?.FormulaText)) continue;
                        string rawEval = dataSheet.Rows[r][c];
                        meta.OriginalRawValue = rawEval;
                        vmSheet.Rows[r].SetMetadata(c, meta);
                        string display = FormatNumericDisplay(rawEval, meta.CustomNumberFormat);
                        vmSheet.Rows[r].SetValueSilent(c, display);
                    }
                }
            }
        }
        finally
        {
            _suppressCellEditUndo = false;
        }

        StyleVersion++;
        RequestRefreshGridStyles?.Invoke();
    }

    [RelayCommand]
    private void ToggleCellBold() => MutateActiveCellStyle(m => m.IsBold = !(m.IsBold == true));

    [RelayCommand]
    private void ToggleCellItalic() => MutateActiveCellStyle(m => m.IsItalic = !(m.IsItalic == true));

    [RelayCommand]
    private void SetCellAlignment(string? alignment)
    {
        if (string.IsNullOrWhiteSpace(alignment)) return;
        MutateActiveCellStyle(m => m.HorizontalAlignment = alignment);
    }

    [RelayCommand]
    private void SetCellFillColor(string? hex)
    {
        MutateActiveCellStyle(m => m.FillHex = string.Equals(hex, "NONE", StringComparison.OrdinalIgnoreCase) ? null : hex);
    }

    [RelayCommand]
    private void SetCellFontColor(string? hex)
    {
        MutateActiveCellStyle(m => m.FontColorHex = string.Equals(hex, "NONE", StringComparison.OrdinalIgnoreCase) ? null : hex);
    }

    [RelayCommand]
    private void SetCellNumberFormat(string? formatName)
    {
        if (string.IsNullOrWhiteSpace(formatName)) return;
        MutateActiveCellStyle(m =>
        {
            m.CustomNumberFormat = formatName;
            string raw = m.OriginalRawValue ?? ActiveSheet!.Rows[SelectedRowIndex][Math.Max(0, SelectedColumnIndex)];
            string formatted = FormatNumericDisplay(raw, formatName);
            _suppressCellEditUndo = true;
            try { ActiveSheet!.Rows[SelectedRowIndex].SetValueSilent(Math.Max(0, SelectedColumnIndex), formatted); }
            finally { _suppressCellEditUndo = false; }
        });
    }

    [RelayCommand]
    private void ToggleFreezeTopRow()
    {
        if (ActiveSheet is null) return;
        PushUndoSnapshot();
        ActiveSheet.FreezeTopRow = !ActiveSheet.FreezeTopRow;
        IsDirty = true;
        OnPropertyChanged(nameof(FreezeTopRow));
        OnPropertyChanged(nameof(FrozenHeaderCells));
    }

    [RelayCommand]
    private void DismissLegacyBanner() => LegacyBannerMessage = null;

    [RelayCommand]
    private async Task ConvertLegacyWithLibreOfficeAsync()
    {
        try
        {
            string converted = await LegacyOle2Detector.ConvertWithLibreOfficeAsync(OriginalFilePath, ".xlsx");
            if (RequestOpenConvertedFileAsync is not null)
                await RequestOpenConvertedFileAsync.Invoke(converted);
        }
        catch (Exception ex)
        {
            LegacyBannerMessage = $"LibreOffice conversion failed: {ex.Message}";
        }
    }

    public string CopySelectionAsTsv()
    {
        if (ActiveSheet is null || SelectedRowIndex < 0 || SelectedRowIndex >= ActiveSheet.Rows.Count)
            return string.Empty;
        int col = Math.Max(0, SelectedColumnIndex);
        var meta = ActiveSheet.Rows[SelectedRowIndex].GetMetadata(col);
        return !string.IsNullOrWhiteSpace(meta?.FormulaText)
            ? "=" + meta.FormulaText
            : ActiveSheet.Rows[SelectedRowIndex][col];
    }

    public void PasteTsvAtActiveCell(string tsv)
    {
        if (ActiveSheet is null || string.IsNullOrEmpty(tsv) || IsReadOnly) return;
        int startRow = Math.Max(0, SelectedRowIndex);
        int startCol = Math.Max(0, SelectedColumnIndex);

        var lines = tsv.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n').Split('\n');
        if (lines.Length == 0) return;

        PushUndoSnapshot();
        bool columnsExpanded = false;
        _suppressCellEditUndo = true;
        try
        {
            for (int dr = 0; dr < lines.Length; dr++)
            {
                string[] cells = lines[dr].Split('\t');
                int rIdx = startRow + dr;
                while (ActiveSheet.Rows.Count <= rIdx)
                {
                    ActiveSheet.Rows.Add(new SpreadsheetRowViewModel([], ActiveSheet.ColumnCount, OnCellEdited));
                }
                var row = ActiveSheet.Rows[rIdx];
                if (startCol + cells.Length > ActiveSheet.ColumnCount)
                {
                    ActiveSheet.ColumnCount = startCol + cells.Length;
                    foreach (var existing in ActiveSheet.Rows) existing.EnsureColumns(ActiveSheet.ColumnCount);
                    columnsExpanded = true;
                }
                for (int dc = 0; dc < cells.Length; dc++)
                {
                    int cIdx = startCol + dc;
                    string val = cells[dc];
                    var meta = row.GetMetadata(cIdx)?.Clone() ?? new SpreadsheetCellMetadata();
                    if (val.StartsWith('=') && val.Length > 1)
                    {
                        meta.FormulaText = val[1..];
                        meta.FormulaMutated = true;
                        ActiveSheet.FormulaMutated = true;
                    }
                    else
                    {
                        meta.FormulaText = null;
                        meta.OriginalRawValue = val;
                        row.SetValueSilent(cIdx, val);
                    }
                    row.SetMetadata(cIdx, meta);
                }
            }
        }
        finally
        {
            _suppressCellEditUndo = false;
        }

        if (columnsExpanded) RequestRebuildColumns?.Invoke();
        RecalculateFormulasAndRefresh();
        IsDirty = true;
        SyncFormulaBarFromSelection();
        UpdateMetadataBadges();
        OnPropertyChanged(nameof(FrozenHeaderCells));
    }

    private void MutateActiveCellStyle(Action<SpreadsheetCellMetadata> mutator)
    {
        if (ActiveSheet is null || SelectedRowIndex < 0 || SelectedRowIndex >= ActiveSheet.Rows.Count || IsReadOnly) return;
        PushUndoSnapshot();
        var meta = GetOrCreateActiveCellMetadata();
        mutator(meta);
        meta.StyleMutated = true;
        ActiveSheet.Rows[SelectedRowIndex].SetMetadata(Math.Max(0, SelectedColumnIndex), meta);
        IsDirty = true;
        StyleVersion++;
        NotifyCellFormatFlags();
        RequestRefreshGridStyles?.Invoke();
    }

    private void NotifyCellFormatFlags()
    {
        OnPropertyChanged(nameof(IsActiveCellBold));
        OnPropertyChanged(nameof(IsActiveCellItalic));
        OnPropertyChanged(nameof(IsActiveCellAlignLeft));
        OnPropertyChanged(nameof(IsActiveCellAlignCenter));
        OnPropertyChanged(nameof(IsActiveCellAlignRight));
        OnPropertyChanged(nameof(ActiveCellFormatName));
        OnPropertyChanged(nameof(FreezeTopRow));
        OnPropertyChanged(nameof(FrozenHeaderCells));
    }

    public static string FormatNumericDisplay(string raw, string? formatName)
    {
        if (string.IsNullOrWhiteSpace(formatName) || formatName.Equals("General", StringComparison.OrdinalIgnoreCase))
            return raw;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double num))
            return raw;

        return formatName.ToLowerInvariant() switch
        {
            "number" => num.ToString("N2", CultureInfo.InvariantCulture),
            "currency" => num.ToString("$#,##0.00;($#,##0.00);$0.00", CultureInfo.InvariantCulture),
            "percent" => (num * 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "%",
            _ => raw
        };
    }
}
