using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PdfStudio.App.ViewModels;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.Controls.RichText;

/// <summary>
/// Interactive horizontal or vertical Word-style page ruler synchronized to document margins
/// and active paragraph indents (supports Inches and Centimeters).
/// </summary>
public sealed class PageRulerControl : Control
{
    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<PageRulerControl, Orientation>(nameof(Orientation), Orientation.Horizontal);

    public static readonly StyledProperty<RichDocWorkspaceViewModel?> WorkspaceProperty =
        AvaloniaProperty.Register<PageRulerControl, RichDocWorkspaceViewModel?>(nameof(Workspace));

    public static readonly StyledProperty<double> ScrollOffsetProperty =
        AvaloniaProperty.Register<PageRulerControl, double>(nameof(ScrollOffset));

    public static readonly StyledProperty<double> PageStartOffsetProperty =
        AvaloniaProperty.Register<PageRulerControl, double>(nameof(PageStartOffset), 24.0);

    public static readonly StyledProperty<string> MeasurementUnitsProperty =
        AvaloniaProperty.Register<PageRulerControl, string>(nameof(MeasurementUnits), "Inches");

    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public RichDocWorkspaceViewModel? Workspace { get => GetValue(WorkspaceProperty); set => SetValue(WorkspaceProperty, value); }
    public double ScrollOffset { get => GetValue(ScrollOffsetProperty); set => SetValue(ScrollOffsetProperty, value); }
    public double PageStartOffset { get => GetValue(PageStartOffsetProperty); set => SetValue(PageStartOffsetProperty, value); }
    public string MeasurementUnits { get => GetValue(MeasurementUnitsProperty); set => SetValue(MeasurementUnitsProperty, value); }

    private enum DragHandle { None, LeftMargin, RightMargin, TopMargin, BottomMargin, FirstLineIndent, LeftIndent, RightIndent }
    private DragHandle _activeDrag = DragHandle.None;

    private IBrush _bgBrush = new SolidColorBrush(Color.Parse("#ECEDF4"));
    private IBrush _activeBrush = Brushes.White;
    private IBrush _borderBrush = new SolidColorBrush(Color.Parse("#C5C6D4"));
    private IBrush _textBrush = new SolidColorBrush(Color.Parse("#444653"));
    private IBrush _accentBrush = new SolidColorBrush(Color.Parse("#3B5BA9"));
    private IPen _borderPen = new Pen(new SolidColorBrush(Color.Parse("#C5C6D4")), 1);
    private IPen _tickPen = new Pen(new SolidColorBrush(Color.Parse("#444653")), 1);
    private bool _resourcesInitialized;

    static PageRulerControl()
    {
        AffectsRender<PageRulerControl>(OrientationProperty, WorkspaceProperty, ScrollOffsetProperty, PageStartOffsetProperty, MeasurementUnitsProperty);
        ClipToBoundsProperty.OverrideDefaultValue<PageRulerControl>(true);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        PdfStudio.App.Themes.ThemeManager.ThemeChanged -= OnThemeChanged;
        PdfStudio.App.Themes.ThemeManager.ThemeChanged += OnThemeChanged;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        RefreshThemeResources();
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        PdfStudio.App.Themes.ThemeManager.ThemeChanged -= OnThemeChanged;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        RefreshThemeResources();
        InvalidateVisual();
    }

    private void OnThemeChanged(PdfStudio.App.Themes.ThemePreset _)
    {
        RefreshThemeResources();
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WorkspaceProperty)
        {
            if (change.OldValue is RichDocWorkspaceViewModel oldVm) oldVm.RequestInvalidateCanvas -= InvalidateVisual;
            if (change.NewValue is RichDocWorkspaceViewModel newVm) newVm.RequestInvalidateCanvas += InvalidateVisual;
        }
    }

    private void RefreshThemeResources()
    {
        bool isDark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        _bgBrush = TryFindBrush("RulerBackgroundBrush", new SolidColorBrush(Color.Parse(isDark ? "#242834" : "#ECEDF4")));
        _activeBrush = TryFindBrush("RulerActiveMarginBrush", new SolidColorBrush(Color.Parse(isDark ? "#2D313F" : "#FFFFFF")));
        _borderBrush = TryFindBrush("M3OutlineVariantBrush", TryFindBrush("HairlineBorderBrush", new SolidColorBrush(Color.Parse(isDark ? "#444653" : "#C5C6D4"))));
        _textBrush = TryFindBrush("M3OnSurfaceVariantBrush", TryFindBrush("TextSecondaryBrush", new SolidColorBrush(Color.Parse(isDark ? "#C5C6D4" : "#444653"))));
        _accentBrush = TryFindBrush("M3PrimaryBrush", TryFindBrush("AccentBrush", new SolidColorBrush(Color.Parse(isDark ? "#B1C5FF" : "#3B5BA9"))));
        _borderPen = new Pen(_borderBrush, 1);
        _tickPen = new Pen(_textBrush, 1);
        _resourcesInitialized = true;
    }

    private double PtToPx => FlowLayoutEngine.PtToDip * ((Workspace?.ZoomPercent ?? 100) / 100.0);
    private double Origin => PageStartOffset - ScrollOffset;
    private bool IsMetric => string.Equals(MeasurementUnits, "Centimeters", StringComparison.OrdinalIgnoreCase);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (!_resourcesInitialized) RefreshThemeResources();

        var vm = Workspace;
        context.FillRectangle(_bgBrush, new Rect(Bounds.Size));
        if (vm is null) return;

        var ps = vm.Document.PageSettings;
        double scale = PtToPx;
        double origin = Origin;
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

        if (Orientation == Orientation.Horizontal)
        {
            double pageW = ps.PageWidthPt * scale;
            double mL = ps.MarginLeftPt * scale;
            double mR = ps.MarginRightPt * scale;
            context.FillRectangle(_activeBrush, new Rect(origin + mL, 3, Math.Max(0, pageW - mL - mR), Math.Max(0, Bounds.Height - 6)));
            context.DrawLine(_borderPen, new Point(0, Bounds.Height - 0.5), new Point(Bounds.Width, Bounds.Height - 0.5));

            DrawTicks(context, ps.PageWidthPt, origin, scale, tf, _textBrush, _tickPen, horizontal: true);

            double xLeft = origin + mL;
            double xRight = origin + pageW - mR;
            var para = vm.SelectedBlock?.BackingParagraph;
            double firstInd = (para?.FirstLineIndentPt ?? 0) * scale;
            double leftInd = (para?.LeftIndentPt ?? 0) * scale;
            double rightInd = (para?.RightIndentPt ?? 0) * scale;

            // First-line indent (top downward triangle), Left indent (bottom upward triangle + bar), Right indent.
            DrawTriangle(context, _accentBrush, xLeft + leftInd + firstInd, 2, pointDown: true);
            DrawTriangle(context, _accentBrush, xLeft + leftInd, Bounds.Height - 8, pointDown: false);
            context.FillRectangle(_accentBrush, new Rect(xLeft + leftInd - 3.5, Bounds.Height - 5, 7, 3));
            DrawTriangle(context, _accentBrush, xRight - rightInd, Bounds.Height - 8, pointDown: false);
        }
        else
        {
            double pageH = ps.PageHeightPt * scale;
            double mT = ps.MarginTopPt * scale;
            double mB = ps.MarginBottomPt * scale;
            context.FillRectangle(_activeBrush, new Rect(3, origin + mT, Math.Max(0, Bounds.Width - 6), Math.Max(0, pageH - mT - mB)));
            context.DrawLine(_borderPen, new Point(Bounds.Width - 0.5, 0), new Point(Bounds.Width - 0.5, Bounds.Height));
            DrawTicks(context, ps.PageHeightPt, origin, scale, tf, _textBrush, _tickPen, horizontal: false);
        }
    }

    private void DrawTicks(DrawingContext ctx, double lengthPt, double origin, double scale, Typeface tf, IBrush textBrush, IPen tickPen, bool horizontal)
    {
        double unitPt = IsMetric ? 28.3464567 : 72.0; // 1 cm or 1 inch
        int minorDivs = IsMetric ? 2 : 4;
        int totalUnits = (int)Math.Ceiling(lengthPt / unitPt);

        for (int u = 0; u <= totalUnits; u++)
        {
            for (int d = 0; d < minorDivs; d++)
            {
                double pt = u * unitPt + d * (unitPt / minorDivs);
                if (pt > lengthPt + 0.5) break;
                double pos = origin + pt * scale;
                if (pos < -20 || pos > (horizontal ? Bounds.Width : Bounds.Height) + 20) continue;

                double tickLen = d == 0 ? 7 : 3.5;
                if (horizontal) ctx.DrawLine(tickPen, new Point(pos, Bounds.Height - tickLen - 1), new Point(pos, Bounds.Height - 1));
                else ctx.DrawLine(tickPen, new Point(Bounds.Width - tickLen - 1, pos), new Point(Bounds.Width - 1, pos));

                if (d == 0 && u > 0)
                {
                    var label = new FormattedText(u.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9.5, textBrush);
                    if (horizontal) ctx.DrawText(label, new Point(pos - label.Width * 0.5, 2));
                    else ctx.DrawText(label, new Point(3, pos - label.Height * 0.5));
                }
            }
        }
    }

    private static void DrawTriangle(DrawingContext ctx, IBrush fill, double centerX, double topY, bool pointDown)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            if (pointDown)
            {
                g.BeginFigure(new Point(centerX - 4, topY), true);
                g.LineTo(new Point(centerX + 4, topY));
                g.LineTo(new Point(centerX, topY + 6));
            }
            else
            {
                g.BeginFigure(new Point(centerX, topY), true);
                g.LineTo(new Point(centerX + 4, topY + 6));
                g.LineTo(new Point(centerX - 4, topY + 6));
            }
            g.EndFigure(true);
        }
        ctx.DrawGeometry(fill, null, geo);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Workspace is null) return;
        var pt = e.GetPosition(this);
        _activeDrag = HitTestHandle(pt);
        if (_activeDrag != DragHandle.None)
        {
            Workspace.BeginContinuousRulerEdit();
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pt = e.GetPosition(this);
        if (_activeDrag == DragHandle.None || Workspace is null)
        {
            var hover = HitTestHandle(pt);
            Cursor = hover == DragHandle.None
                ? Cursor.Default
                : new Cursor(Orientation == Orientation.Horizontal ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth);
            return;
        }

        double scale = PtToPx;
        var ps = Workspace.Document.PageSettings;
        var para = Workspace.SelectedBlock?.BackingParagraph;
        double relPt = ((Orientation == Orientation.Horizontal ? pt.X : pt.Y) - Origin) / scale;

        switch (_activeDrag)
        {
            case DragHandle.LeftMargin:
                Workspace.UpdatePageMargins(ps.MarginTopPt, ps.MarginBottomPt, relPt, ps.MarginRightPt, recordUndo: false);
                break;
            case DragHandle.RightMargin:
                Workspace.UpdatePageMargins(ps.MarginTopPt, ps.MarginBottomPt, ps.MarginLeftPt, ps.PageWidthPt - relPt, recordUndo: false);
                break;
            case DragHandle.TopMargin:
                Workspace.UpdatePageMargins(relPt, ps.MarginBottomPt, ps.MarginLeftPt, ps.MarginRightPt, recordUndo: false);
                break;
            case DragHandle.BottomMargin:
                Workspace.UpdatePageMargins(ps.MarginTopPt, ps.PageHeightPt - relPt, ps.MarginLeftPt, ps.MarginRightPt, recordUndo: false);
                break;
            case DragHandle.LeftIndent when para is not null:
                Workspace.UpdateActiveParagraphIndents(relPt - ps.MarginLeftPt, para.RightIndentPt, para.FirstLineIndentPt, recordUndo: false);
                break;
            case DragHandle.FirstLineIndent when para is not null:
                Workspace.UpdateActiveParagraphIndents(para.LeftIndentPt, para.RightIndentPt, relPt - ps.MarginLeftPt - para.LeftIndentPt, recordUndo: false);
                break;
            case DragHandle.RightIndent when para is not null:
                Workspace.UpdateActiveParagraphIndents(para.LeftIndentPt, ps.PageWidthPt - ps.MarginRightPt - relPt, para.FirstLineIndentPt, recordUndo: false);
                break;
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_activeDrag != DragHandle.None)
        {
            _activeDrag = DragHandle.None;
            e.Pointer.Capture(null);
        }
    }

    private DragHandle HitTestHandle(Point pt)
    {
        var vm = Workspace;
        if (vm is null) return DragHandle.None;
        var ps = vm.Document.PageSettings;
        double scale = PtToPx;
        double origin = Origin;
        const double tol = 7.0;

        if (Orientation == Orientation.Horizontal)
        {
            double xL = origin + ps.MarginLeftPt * scale;
            double xR = origin + (ps.PageWidthPt - ps.MarginRightPt) * scale;
            var p = vm.SelectedBlock?.BackingParagraph;
            double xLI = xL + (p?.LeftIndentPt ?? 0) * scale;
            double xFI = xLI + (p?.FirstLineIndentPt ?? 0) * scale;
            double xRI = xR - (p?.RightIndentPt ?? 0) * scale;

            if (pt.Y <= 9 && Math.Abs(pt.X - xFI) <= tol) return DragHandle.FirstLineIndent;
            if (pt.Y >= Bounds.Height - 10 && Math.Abs(pt.X - xLI) <= tol) return DragHandle.LeftIndent;
            if (pt.Y >= Bounds.Height - 10 && Math.Abs(pt.X - xRI) <= tol) return DragHandle.RightIndent;
            if (Math.Abs(pt.X - xL) <= tol) return DragHandle.LeftMargin;
            if (Math.Abs(pt.X - xR) <= tol) return DragHandle.RightMargin;
        }
        else
        {
            double yT = origin + ps.MarginTopPt * scale;
            double yB = origin + (ps.PageHeightPt - ps.MarginBottomPt) * scale;
            if (Math.Abs(pt.Y - yT) <= tol) return DragHandle.TopMargin;
            if (Math.Abs(pt.Y - yB) <= tol) return DragHandle.BottomMargin;
        }
        return DragHandle.None;
    }

    private IBrush TryFindBrush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var res) && res is IBrush b ? b : fallback;
}
