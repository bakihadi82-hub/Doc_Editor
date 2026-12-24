using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.Controls.RichText;

public sealed partial class RichDocumentCanvasControl
{
    private static readonly IBrush DefaultPaperBrush = Brushes.White;
    private static readonly IBrush DefaultShadowBrush = new SolidColorBrush(Color.Parse("#22000000"));
    private static readonly IBrush DefaultSearchMatchBrush = new SolidColorBrush(Color.Parse("#55FACC15"));
    private static readonly IBrush DefaultHeaderFooterBrush = new SolidColorBrush(Color.Parse("#6B7280"));
    private static readonly IBrush DefaultPreeditBg = new SolidColorBrush(Color.Parse("#FFF4CE"));
    private static readonly IPen DefaultCaretPen = new Pen(new SolidColorBrush(Color.Parse("#191B23")), 1.5);
    private static readonly Typeface HfTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);

    private IBrush _paperBrush = DefaultPaperBrush;
    private IBrush _paperShadowBrush = DefaultShadowBrush;
    private IBrush _selectionBrush = new SolidColorBrush(Color.Parse("#333B5BA9"));
    private IBrush _activeCellBrush = new SolidColorBrush(Color.Parse("#143B5BA9"));
    private IBrush _pageBreakBg = new SolidColorBrush(Color.Parse("#143B5BA9"));
    private IPen _paperBorderPen = new Pen(new SolidColorBrush(Color.Parse("#C5C6D4")), 1);
    private IPen _imageFocusPen = new Pen(new SolidColorBrush(Color.Parse("#3B5BA9")), 1.5);
    private IPen _spellSquigglePen = new Pen(new SolidColorBrush(Color.Parse("#BA1A1A")), 1.1);
    private IPen _pageBreakPen = new Pen(new SolidColorBrush(Color.Parse("#8E909E")), 1, new DashStyle([4, 4], 0));

    private void RefreshThemeResources()
    {
        bool isDark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        _paperBrush = TryFindBrush("PaperSurfaceBrush", DefaultPaperBrush);
        _paperShadowBrush = isDark
            ? new SolidColorBrush(Color.Parse("#52000000"))
            : new SolidColorBrush(Color.Parse("#22000000"));

        var borderBrush = TryFindBrush("PageBorderBrush", new SolidColorBrush(Color.Parse("#C5C6D4")));
        _paperBorderPen = new Pen(borderBrush, 1);

        var accent = TryFindBrush("M3PrimaryBrush", new SolidColorBrush(Color.Parse("#3B5BA9")));
        if (accent is ISolidColorBrush solidAccent)
        {
            var c = solidAccent.Color;
            _selectionBrush = new SolidColorBrush(Color.FromArgb(0x38, c.R, c.G, c.B));
            _activeCellBrush = new SolidColorBrush(Color.FromArgb(0x18, c.R, c.G, c.B));
            _pageBreakBg = new SolidColorBrush(Color.FromArgb(0x16, c.R, c.G, c.B));
            _imageFocusPen = new Pen(solidAccent, 1.5);
        }

        var errorBrush = TryFindBrush("M3ErrorBrush", new SolidColorBrush(Color.Parse("#BA1A1A")));
        _spellSquigglePen = new Pen(errorBrush, 1.1);

        var outlineBrush = TryFindBrush("M3OutlineBrush", new SolidColorBrush(Color.Parse("#8E909E")));
        _pageBreakPen = new Pen(outlineBrush, 1, new DashStyle([4, 4], 0));
    }

    private IBrush TryFindBrush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var res) && res is IBrush b ? b : fallback;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var vm = Workspace;
        if (vm is null) return;

        // Render must NEVER invoke external notifications or mutate other visuals.
        if (_layout is null || _builtDocVersion != vm.DocumentVersion || _builtZoom != vm.ZoomPercent)
        {
            BuildLayoutIfNeeded(ResolveLayoutWidth(Bounds.Width), notifyMetrics: false);
        }
        if (_layout is null) return;

        var layout = _layout;
        double zoom = layout.ZoomFactor;
        var ps = layout.PageSettings;
        double viewTop = _viewportHeight > 0 ? _viewportTop - 80 : -80;
        double viewBottom = _viewportHeight > 0 ? _viewportTop + _viewportHeight + 80 : Bounds.Height + 80;

        // 1. Draw visible paper sheets + headers/footers.
        int totalPages = layout.Pages.Count;
        double hfSize = Math.Max(8, 9 * FlowLayoutEngine.PtToDip * zoom);

        for (int pi = 0; pi < layout.Pages.Count; pi++)
        {
            var pg = layout.Pages[pi];
            var sr = pg.SheetRect;
            if (sr.Bottom < viewTop || sr.Top > viewBottom) continue;

            context.DrawRectangle(_paperShadowBrush, null,
                new Rect(sr.X + 2, sr.Y + 3, sr.Width, sr.Height));
            context.DrawRectangle(_paperBrush, _paperBorderPen, sr);

            if (!string.IsNullOrWhiteSpace(ps.HeaderText))
            {
                var hft = new FormattedText(ps.HeaderText, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, HfTypeface, hfSize, DefaultHeaderFooterBrush);
                context.DrawText(hft, new Point(pg.ContentRect.X, sr.Y + Math.Max(8, ps.HeaderMarginPt * FlowLayoutEngine.PtToDip * zoom * 0.5)));
            }

            if (!string.IsNullOrWhiteSpace(ps.FooterText) || ps.ShowPageNumbers)
            {
                double fy = sr.Bottom - Math.Max(20, ps.FooterMarginPt * FlowLayoutEngine.PtToDip * zoom);
                if (!string.IsNullOrWhiteSpace(ps.FooterText))
                {
                    var ft = new FormattedText(ps.FooterText, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, HfTypeface, hfSize, DefaultHeaderFooterBrush);
                    context.DrawText(ft, new Point(pg.ContentRect.X, fy));
                }
                if (ps.ShowPageNumbers)
                {
                    string numStr = $"Page {pg.PageIndex + 1} of {totalPages}";
                    var pt = new FormattedText(numStr, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, HfTypeface, hfSize, DefaultHeaderFooterBrush);
                    context.DrawText(pt, new Point(Math.Max(pg.ContentRect.X, pg.ContentRect.Right - pt.Width), fy));
                }
            }
        }

        // 2. Search match highlights (viewport-culled via O(1) block slice bounds).
        var searchMatches = vm.DetailedSearchMatches;
        for (int mi = 0; mi < searchMatches.Count; mi++)
        {
            var match = searchMatches[mi];
            if (!IsBlockVisible(layout, match.BlockIndex, viewTop, viewBottom)) continue;
            foreach (var r in FlowLayoutEngine.GetTextRangeRects(layout, match.BlockIndex, match.StartOffset, match.Length, match.TableRow, match.TableCol))
            {
                if (r.Bottom < viewTop || r.Top > viewBottom) continue;
                context.FillRectangle(DefaultSearchMatchBrush, r);
            }
        }

        // 3. Selection highlight across paragraphs/pages (viewport-culled).
        if (!vm.Selection.IsEmpty)
        {
            foreach (var r in FlowLayoutEngine.GetSelectionRects(layout, vm.Selection))
            {
                if (r.Bottom < viewTop || r.Top > viewBottom) continue;
                context.FillRectangle(_selectionBrush, r);
            }
        }

        // 4. Blocks (paragraphs, tables, images, page breaks, HRs) — all viewport-culled.
        for (int bi = 0; bi < layout.AllBlocks.Count; bi++)
        {
            var b = layout.AllBlocks[bi];
            if (b.Bounds.Bottom < viewTop || b.Bounds.Top > viewBottom) continue;

            if (b.Block is FlowTableBlock tbl)
            {
                DrawTable(context, b, tbl, vm.Selection, viewTop, viewBottom);
                continue;
            }

            if (b.Block is FlowPageBreakBlock)
            {
                double midY = b.Bounds.Center.Y;
                context.FillRectangle(_pageBreakBg, b.Bounds);
                context.DrawLine(_pageBreakPen, new Point(b.Bounds.Left, midY), new Point(b.Bounds.Right, midY));
                var label = new FormattedText("Page Break", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, HfTypeface, 9.5, DefaultHeaderFooterBrush);
                context.DrawText(label, new Point(b.Bounds.Center.X - label.Width * 0.5, midY - label.Height * 0.5));
                continue;
            }

            if (b.Block is FlowHorizontalRuleBlock hr)
            {
                double midY = b.Bounds.Center.Y;
                var pen = new Pen(FlowTextSource.ParseBrush(hr.ColorHex, Brushes.Gray), Math.Max(1, hr.ThicknessPt * zoom));
                context.DrawLine(pen, new Point(b.Bounds.Left, midY), new Point(b.Bounds.Right, midY));
                continue;
            }

            if (b.Block is FlowImageBlock && b.DecodedImage is not null)
            {
                context.DrawImage(b.DecodedImage, b.Bounds);
                if (vm.Selection.Active.BlockIndex == b.BlockIndex && IsFocused)
                {
                    context.DrawRectangle(null, _imageFocusPen, b.Bounds.Inflate(2));
                }
                continue;
            }

            if (!string.IsNullOrWhiteSpace(b.ShadingHex))
            {
                context.FillRectangle(FlowTextSource.ParseBrush(b.ShadingHex, Brushes.Transparent), b.TextBounds.Inflate(new Thickness(4, 1)));
            }
            if (!string.IsNullOrWhiteSpace(b.BorderLeftHex))
            {
                var lp = new Pen(FlowTextSource.ParseBrush(b.BorderLeftHex, Brushes.SteelBlue), 3 * zoom);
                context.DrawLine(lp, new Point(b.TextBounds.X - 8 * zoom, b.TextBounds.Top), new Point(b.TextBounds.X - 8 * zoom, b.TextBounds.Bottom));
            }
            if (!string.IsNullOrWhiteSpace(b.BorderBottomHex))
            {
                var bp = new Pen(FlowTextSource.ParseBrush(b.BorderBottomHex, Brushes.Gray), 1 * zoom);
                context.DrawLine(bp, new Point(b.TextBounds.Left, b.TextBounds.Bottom + 2), new Point(b.TextBounds.Right, b.TextBounds.Bottom + 2));
            }

            if (!string.IsNullOrEmpty(b.ListMarker))
            {
                var mf = new FormattedText(b.ListMarker, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, HfTypeface, Math.Max(10, 11 * FlowLayoutEngine.PtToDip * zoom), Brushes.Black);
                context.DrawText(mf, b.ListMarkerRect.TopLeft);
            }

            if (b.TextLayout is not null)
            {
                int totalLines = b.TextLayout.TextLines.Count;
                int startLine = Math.Clamp(b.SliceStartLine, 0, totalLines);
                int endLine = b.SliceEndLine < 0 ? totalLines : Math.Clamp(b.SliceEndLine, startLine, totalLines);
                if (startLine == 0 && endLine >= totalLines)
                {
                    b.TextLayout.Draw(context, b.TextBounds.TopLeft);
                }
                else
                {
                    double lineY = 0;
                    for (int li = startLine; li < endLine; li++)
                    {
                        var line = b.TextLayout.TextLines[li];
                        line.Draw(context, new Point(b.TextBounds.X + line.Start, b.TextBounds.Y + lineY));
                        lineY += line.Height;
                    }
                }
            }
        }

        // 5. Crisp wavy red spellcheck underlines (strictly viewport-culled).
        var spellingErrors = vm.SpellingErrors;
        for (int ei = 0; ei < spellingErrors.Count; ei++)
        {
            var err = spellingErrors[ei];
            if (!IsBlockVisible(layout, err.BlockIndex, viewTop, viewBottom)) continue;
            foreach (var r in FlowLayoutEngine.GetTextRangeRects(layout, err.BlockIndex, err.StartOffset, err.Length, err.TableRow, err.TableCol))
            {
                if (r.Bottom < viewTop || r.Top > viewBottom) continue;
                DrawSquiggle(context, r.Left, r.Right, r.Bottom - 2);
            }
        }

        // 6. Blinking caret & IME preedit overlay.
        if (IsFocused && _caretVisible && vm.Selection.IsEmpty)
        {
            var caret = FlowLayoutEngine.GetCaretRect(layout, vm.Selection.Active);
            if (caret != default && caret.Bottom >= viewTop && caret.Top <= viewBottom)
            {
                context.DrawLine(DefaultCaretPen, caret.TopLeft, caret.BottomLeft);
                if (!string.IsNullOrEmpty(_preeditText))
                {
                    var pre = new FormattedText(_preeditText, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, HfTypeface, 14 * zoom, Brushes.Black);
                    var bgRect = new Rect(caret.X, caret.Y, pre.Width + 4, Math.Max(caret.Height, pre.Height));
                    context.FillRectangle(DefaultPreeditBg, bgRect);
                    context.DrawText(pre, new Point(caret.X + 2, caret.Y));
                    context.DrawLine(DefaultCaretPen, new Point(caret.X, bgRect.Bottom), new Point(caret.X + pre.Width + 2, bgRect.Bottom));
                }
            }
        }
    }

    private static bool IsBlockVisible(FlowLayoutDocument layout, int blockIndex, double viewTop, double viewBottom)
    {
        var slices = layout.GetBlockSlices(blockIndex);
        for (int i = 0; i < slices.Count; i++)
        {
            var b = slices[i].Bounds;
            if (b.Bottom >= viewTop && b.Top <= viewBottom) return true;
        }
        return false;
    }

    private void DrawTable(DrawingContext context, LaidOutBlock b, FlowTableBlock tbl, FlowSelection sel, double viewTop, double viewBottom)
    {
        var borderPen = new Pen(FlowTextSource.ParseBrush(tbl.BorderColorHex, Brushes.Silver), 0.8);
        for (int ci = 0; ci < b.TableCells.Count; ci++)
        {
            var cell = b.TableCells[ci];
            if (cell.Bounds.Bottom < viewTop || cell.Bounds.Top > viewBottom) continue;
            if (!string.IsNullOrWhiteSpace(cell.ShadingHex))
                context.FillRectangle(FlowTextSource.ParseBrush(cell.ShadingHex, Brushes.White), cell.Bounds);
            if (sel.Active.BlockIndex == b.BlockIndex && sel.Active.TableRow == cell.Row && sel.Active.TableCol == cell.Col)
                context.FillRectangle(_activeCellBrush, cell.Bounds);
            context.DrawRectangle(null, borderPen, cell.Bounds);
            cell.Layout.Draw(context, cell.TextBounds.TopLeft);
        }
    }

    private void DrawSquiggle(DrawingContext context, double x1, double x2, double y)
    {
        if (x2 <= x1 + 2) return;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(x1, y), false);
            double x = x1;
            bool up = false;
            while (x < x2)
            {
                x = Math.Min(x2, x + 3.0);
                ctx.LineTo(new Point(x, up ? y - 1.4 : y + 1.4));
                up = !up;
            }
        }
        context.DrawGeometry(null, _spellSquigglePen, geo);
    }
}
