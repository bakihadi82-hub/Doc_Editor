using Avalonia;
using Avalonia.Controls;
using PdfStudio.App.Controls.RichText;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Editors;

public partial class RichDocEditorView : UserControl
{
    private RichDocWorkspaceViewModel? _vm;

    public RichDocEditorView()
    {
        InitializeComponent();
        DocCanvas.ScrollToRectRequested += OnScrollToRectRequested;
        DocCanvas.LayoutUpdatedMetrics += SyncRulerOffsets;
        SizeChanged += (_, _) => SyncRulerOffsets();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.RequestScrollToPage -= OnScrollToPageRequested;
            _vm = null;
        }
        base.OnDataContextChanged(e);
        if (DataContext is RichDocWorkspaceViewModel vm)
        {
            _vm = vm;
            _vm.RequestScrollToPage += OnScrollToPageRequested;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.RequestScrollToPage -= OnScrollToPageRequested;
            _vm = null;
        }
        base.OnDetachedFromVisualTree(e);
    }

    private void OnScrollToPageRequested(int oneBasedPage)
    {
        if (DocCanvas.CurrentLayout is { Pages.Count: > 0 } layout)
        {
            int idx = Math.Clamp(oneBasedPage - 1, 0, layout.Pages.Count - 1);
            double targetY = Math.Max(0, layout.Pages[idx].SheetRect.Y - 12);
            DocumentScrollViewer.Offset = new Vector(DocumentScrollViewer.Offset.X, targetY);
        }
    }

    private void OnDocumentScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        SyncRulerOffsets();
        if (DataContext is RichDocWorkspaceViewModel vm && DocCanvas.CurrentLayout is { } layout && layout.Pages.Count > 0)
        {
            double midY = DocumentScrollViewer.Offset.Y + DocumentScrollViewer.Viewport.Height * 0.3;
            var pg = layout.Pages.FirstOrDefault(p => p.SheetRect.Bottom >= midY) ?? layout.Pages[^1];
            vm.UpdatePageCounts(pg.PageIndex + 1, layout.Pages.Count);
        }
    }

    private void SyncRulerOffsets()
    {
        HorizontalRuler.ScrollOffset = DocumentScrollViewer.Offset.X;
        VerticalRuler.ScrollOffset = DocumentScrollViewer.Offset.Y;

        if (DocCanvas.CurrentLayout is { Pages.Count: > 0 } layout)
        {
            HorizontalRuler.PageStartOffset = layout.Pages[0].SheetRect.X;
            VerticalRuler.PageStartOffset = layout.Pages[0].SheetRect.Y;
        }
        else
        {
            HorizontalRuler.PageStartOffset = FlowLayoutEngine.CanvasPadDip;
            VerticalRuler.PageStartOffset = FlowLayoutEngine.CanvasPadDip;
        }
    }

    private void OnScrollToRectRequested(Rect rect)
    {
        double top = DocumentScrollViewer.Offset.Y;
        double bottom = top + DocumentScrollViewer.Viewport.Height;
        if (rect.Top < top)
        {
            DocumentScrollViewer.Offset = new Vector(DocumentScrollViewer.Offset.X, Math.Max(0, rect.Top - 16));
        }
        else if (rect.Bottom > bottom && DocumentScrollViewer.Viewport.Height > 0)
        {
            DocumentScrollViewer.Offset = new Vector(DocumentScrollViewer.Offset.X, Math.Max(0, rect.Bottom - DocumentScrollViewer.Viewport.Height + 16));
        }
    }
}
