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
        DocumentScrollViewer.PropertyChanged += OnScrollViewerPropertyChanged;
        SizeChanged += (_, _) => PushViewportAndRulers();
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

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        PushViewportAndRulers();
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

    private void OnScrollViewerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.ViewportProperty || e.Property == ScrollViewer.OffsetProperty)
        {
            PushViewportAndRulers();
        }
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
        PushViewportAndRulers();
        if (DataContext is RichDocWorkspaceViewModel vm && DocCanvas.CurrentLayout is { } layout && layout.Pages.Count > 0)
        {
            double midY = DocumentScrollViewer.Offset.Y + DocumentScrollViewer.Viewport.Height * 0.3;
            var pg = layout.Pages.FirstOrDefault(p => p.SheetRect.Bottom >= midY) ?? layout.Pages[^1];
            vm.UpdatePageCounts(pg.PageIndex + 1, layout.Pages.Count);
        }
    }

    private void PushViewportAndRulers()
    {
        DocCanvas.SetViewportMetrics(
            DocumentScrollViewer.Viewport.Width,
            DocumentScrollViewer.Offset.Y,
            DocumentScrollViewer.Viewport.Height);
        SyncRulerOffsets();
    }

    private void SyncRulerOffsets()
    {
        double ox = DocumentScrollViewer.Offset.X;
        double oy = DocumentScrollViewer.Offset.Y;
        if (Math.Abs(HorizontalRuler.ScrollOffset - ox) >= 0.01) HorizontalRuler.ScrollOffset = ox;
        if (Math.Abs(VerticalRuler.ScrollOffset - oy) >= 0.01) VerticalRuler.ScrollOffset = oy;

        double px = FlowLayoutEngine.CanvasPadDip;
        double py = FlowLayoutEngine.CanvasPadDip;
        if (DocCanvas.CurrentLayout is { Pages.Count: > 0 } layout)
        {
            px = layout.Pages[0].SheetRect.X;
            py = layout.Pages[0].SheetRect.Y;
        }
        if (Math.Abs(HorizontalRuler.PageStartOffset - px) >= 0.01) HorizontalRuler.PageStartOffset = px;
        if (Math.Abs(VerticalRuler.PageStartOffset - py) >= 0.01) VerticalRuler.PageStartOffset = py;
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
