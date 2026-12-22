using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PdfStudio.Core.Annotations;
using PdfStudio.Core.Documents;

namespace PdfStudio.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private int _editingPdfPageIndex = -1;
    private PdfTextBlock? _editingPdfBlock;
    private PdfTextEdit? _editingExistingPdfTextEdit;
    private List<(int PageIndex, PdfRect BoundsPt)> _selectedPdfLineBoxesPt = [];

    [ObservableProperty] private bool _isPdfSelectionPillVisible;
    [ObservableProperty] private double _pdfSelectionPillX;
    [ObservableProperty] private double _pdfSelectionPillY;
    [ObservableProperty] private string _selectedPdfText = string.Empty;
    [ObservableProperty] private bool _isInlinePdfTextEditOpen;
    [ObservableProperty] private double _inlinePdfTextEditX;
    [ObservableProperty] private double _inlinePdfTextEditY;
    [ObservableProperty] private double _inlinePdfTextEditWidth = 180;
    [ObservableProperty] private double _inlinePdfTextEditHeight = 28;
    [ObservableProperty] private double _inlinePdfTextEditFontSizePx = 14;
    [ObservableProperty] private string _inlinePdfTextEditValue = string.Empty;

    public event Action? RequestFocusInlinePdfTextEdit;
    public event Action? RequestShowPdfSelectionUpdated;

    public async Task<PdfPageTextLayout?> GetOrLoadPageTextLayoutAsync(int displayPageIndex)
    {
        var pdfTab = ActivePdfTab;
        if (pdfTab is null || displayPageIndex < 0 || displayPageIndex >= Pages.Count) return null;

        if (pdfTab.TextLayoutCache.TryGetValue(displayPageIndex, out var cached)) return cached;

        var page = Pages[displayPageIndex];
        if (page.IsBlankPage || !_renderEngine.IsOpen)
        {
            var empty = new PdfPageTextLayout(displayPageIndex, page.WidthPoints, page.HeightPoints, []);
            pdfTab.TextLayoutCache[displayPageIndex] = empty;
            return empty;
        }

        int quarterTurns = ((page.RotationDegrees / 90) % 4 + 4) % 4;
        var layout = await _renderEngine.GetPageTextLayoutAsync(page.EffectiveSourcePageIndex, quarterTurns);
        var mapped = new PdfPageTextLayout(displayPageIndex, layout.PageWidthPt, layout.PageHeightPt, layout.Chars);
        pdfTab.TextLayoutCache[displayPageIndex] = mapped;
        return mapped;
    }

    public void UpdatePdfTextSelection(
        PdfTextSelectionSpan? span,
        string selectedText,
        List<(int PageIndex, PdfRect BoundsPt)> lineBoxesPt,
        Rect anchorBoundsDip,
        double viewportWidthDip,
        double viewportHeightDip)
    {
        if (ActivePdfTab is null) return;
        ActivePdfTab.ActiveSelection = span;
        SelectedPdfText = selectedText;
        _selectedPdfLineBoxesPt = lineBoxesPt;

        if (span is null || lineBoxesPt.Count == 0 || string.IsNullOrEmpty(selectedText))
        {
            IsPdfSelectionPillVisible = false;
            RequestShowPdfSelectionUpdated?.Invoke();
            return;
        }

        if (anchorBoundsDip.Bottom < 0 || anchorBoundsDip.Top > viewportHeightDip)
        {
            IsPdfSelectionPillVisible = false;
            RequestShowPdfSelectionUpdated?.Invoke();
            return;
        }

        const double pillW = 360;
        const double pillH = 36;
        double x = Math.Clamp(anchorBoundsDip.Center.X - pillW * 0.5, 12, Math.Max(12, viewportWidthDip - pillW - 12));
        double y = anchorBoundsDip.Top - pillH - 8;
        if (y < 12)
        {
            y = Math.Min(Math.Max(12, viewportHeightDip - pillH - 68), anchorBoundsDip.Bottom + 8);
        }

        PdfSelectionPillX = x;
        PdfSelectionPillY = y;
        IsPdfSelectionPillVisible = true;
        RequestShowPdfSelectionUpdated?.Invoke();
    }

    public void ClearPdfTextSelection()
    {
        if (ActivePdfTab is not null) ActivePdfTab.ActiveSelection = null;
        SelectedPdfText = string.Empty;
        _selectedPdfLineBoxesPt.Clear();
        IsPdfSelectionPillVisible = false;
        RequestShowPdfSelectionUpdated?.Invoke();
    }

    [RelayCommand]
    private async Task CopySelectedPdfTextAsync()
    {
        if (string.IsNullOrEmpty(SelectedPdfText) || RequestCopyToClipboard is null) return;
        await RequestCopyToClipboard.Invoke(SelectedPdfText);
        ShowToast("Copied selected text");
    }

    [RelayCommand] private void ApplySelectionHighlight() => ApplySelectionMarkup(AnnotationKind.Highlight, "#FACC15");
    [RelayCommand] private void ApplySelectionUnderline() => ApplySelectionMarkup(AnnotationKind.Underline, "#3B82F6");
    [RelayCommand] private void ApplySelectionStrikeout() => ApplySelectionMarkup(AnnotationKind.Strikeout, "#EF4444");
    [RelayCommand] private void ApplySelectionRedact() => ApplySelectionMarkup(AnnotationKind.Redaction, "#000000");

    private void ApplySelectionMarkup(AnnotationKind kind, string colorHex)
    {
        if (ActivePdfTab is null || _selectedPdfLineBoxesPt.Count == 0) return;

        PushUndoSnapshot(ActivePdfTab);
        foreach (var pageGroup in _selectedPdfLineBoxesPt.GroupBy(b => b.PageIndex))
        {
            var rects = pageGroup.Select(g => g.BoundsPt).ToList();
            double left = rects.Min(r => r.Left);
            double top = rects.Min(r => r.Top);
            double right = rects.Max(r => r.Right);
            double bottom = rects.Max(r => r.Bottom);

            if (kind == AnnotationKind.Redaction)
            {
                foreach (var r in rects)
                {
                    ActivePdfTab.EditPlan.Annotations.Add(new PdfAnnotation
                    {
                        PageIndex = pageGroup.Key,
                        Kind = AnnotationKind.Redaction,
                        BoundsPt = r,
                        ColorHex = colorHex
                    });
                }
            }
            else
            {
                ActivePdfTab.EditPlan.Annotations.Add(new PdfAnnotation
                {
                    PageIndex = pageGroup.Key,
                    Kind = kind,
                    BoundsPt = new PdfRect(left, top, right, bottom),
                    HighlightRectsPt = rects,
                    ColorHex = colorHex,
                    StrokeWidthPt = 2.0
                });
            }
        }

        ActivePdfTab.EditPlan.HasChanges = true;
        HasUnsavedChanges = true;
        ClearPdfTextSelection();
        NotifyAnnotationStateChanged();
        RequestInvalidateCanvas?.Invoke();
    }

    public bool TryGetEditingPdfBlockInfo(out int pageIndex, out PdfRect boundsPt, out double fontSizePt)
    {
        if (IsInlinePdfTextEditOpen && _editingPdfBlock is not null && _editingPdfPageIndex >= 0)
        {
            pageIndex = _editingPdfPageIndex;
            boundsPt = _editingExistingPdfTextEdit?.OriginalBoundsPt ?? _editingPdfBlock.BoundsPt;
            fontSizePt = _editingExistingPdfTextEdit?.FontSizePt ?? _editingPdfBlock.FontSizePt;
            return true;
        }
        pageIndex = -1;
        boundsPt = new PdfRect(0, 0, 0, 0);
        fontSizePt = 12;
        return false;
    }

    public void UpdateInlinePdfTextEditLayout(Rect boundsDip, double zoomFactor)
    {
        if (!IsInlinePdfTextEditOpen) return;
        InlinePdfTextEditX = Math.Max(8, boundsDip.Left - 4);
        InlinePdfTextEditY = Math.Max(8, boundsDip.Top - 4);
        InlinePdfTextEditWidth = Math.Clamp(boundsDip.Width + 48, 120, 560);
        InlinePdfTextEditHeight = Math.Clamp(boundsDip.Height + 14, 30, 180);
        double fontSizePt = _editingExistingPdfTextEdit?.FontSizePt ?? _editingPdfBlock?.FontSizePt ?? 12.0;
        InlinePdfTextEditFontSizePx = Math.Clamp(fontSizePt * (96.0 / 72.0) * zoomFactor, 10, 48);
    }

    public void BeginInlinePdfTextEdit(
        int pageIndex,
        PdfTextBlock block,
        Rect boundsDip,
        double zoomFactor,
        PdfTextEdit? existingEdit)
    {
        _editingPdfPageIndex = pageIndex;
        _editingPdfBlock = block;
        _editingExistingPdfTextEdit = existingEdit;

        InlinePdfTextEditX = Math.Max(8, boundsDip.Left - 4);
        InlinePdfTextEditY = Math.Max(8, boundsDip.Top - 4);
        InlinePdfTextEditWidth = Math.Clamp(boundsDip.Width + 48, 120, 560);
        InlinePdfTextEditHeight = Math.Clamp(boundsDip.Height + 14, 30, 180);
        double fontSizePt = existingEdit?.FontSizePt ?? block.FontSizePt;
        InlinePdfTextEditFontSizePx = Math.Clamp(fontSizePt * (96.0 / 72.0) * zoomFactor, 10, 48);
        InlinePdfTextEditValue = existingEdit?.NewText ?? block.Text;
        IsInlinePdfTextEditOpen = true;
        RequestFocusInlinePdfTextEdit?.Invoke();
    }

    [RelayCommand]
    private void CommitInlinePdfTextEdit()
    {
        if (!IsInlinePdfTextEditOpen || _editingPdfBlock is null || _editingPdfPageIndex < 0)
        {
            CancelInlinePdfTextEdit();
            return;
        }

        CommitPdfTextEditDirect(new PdfTextEdit
        {
            Id = _editingExistingPdfTextEdit?.Id ?? Guid.NewGuid(),
            PageIndex = _editingPdfPageIndex,
            OriginalBoundsPt = _editingExistingPdfTextEdit?.OriginalBoundsPt ?? _editingPdfBlock.BoundsPt,
            OriginalText = _editingExistingPdfTextEdit?.OriginalText ?? _editingPdfBlock.Text,
            NewText = InlinePdfTextEditValue ?? string.Empty,
            FontFamily = _editingExistingPdfTextEdit?.FontFamily ?? _editingPdfBlock.FontName,
            FontSizePt = _editingExistingPdfTextEdit?.FontSizePt ?? _editingPdfBlock.FontSizePt
        });
        CancelInlinePdfTextEdit();
    }

    [RelayCommand]
    private void DeleteInlinePdfTextBlock()
    {
        InlinePdfTextEditValue = string.Empty;
        CommitInlinePdfTextEdit();
    }

    [RelayCommand]
    private void CancelInlinePdfTextEdit()
    {
        IsInlinePdfTextEditOpen = false;
        _editingPdfPageIndex = -1;
        _editingPdfBlock = null;
        _editingExistingPdfTextEdit = null;
        InlinePdfTextEditValue = string.Empty;
    }

    public void CommitPdfTextEditDirect(PdfTextEdit edit)
    {
        if (ActivePdfTab is null) return;
        PushUndoSnapshot(ActivePdfTab);
        ActivePdfTab.EditPlan.TextEdits.RemoveAll(e => e.Id == edit.Id);
        ActivePdfTab.EditPlan.TextEdits.Add(edit);
        ActivePdfTab.EditPlan.HasChanges = true;
        HasUnsavedChanges = true;
        RequestInvalidateCanvas?.Invoke();
    }
}
