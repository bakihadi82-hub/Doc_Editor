using Avalonia;
using Avalonia.Media;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.Controls.RichText;

public sealed partial class RichDocumentCanvasControl
{
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.Parse("#33185ABD"));
    private static readonly IBrush SearchMatchBrush = new SolidColorBrush(Color.Parse("#55FACC15"));
    private static readonly IBrush ActiveCellBrush = new SolidColorBrush(Color.Parse("#14185ABD"));
    private static readonly IBrush HeaderFooterBrush = new SolidColorBrush(Color.Parse("#6B7280"));
    private static readonly IPen PaperBorderPen = new Pen(new SolidColorBrush(Color.Parse("#C6C6C6")), 1);
    private static readonly IPen CaretPen = new Pen(new SolidColorBrush(Color.Parse("#1F1F1F")), 1.5);
    private static readonly IPen SpellSquigglePen = new Pen(new SolidColorBrush(Color.Parse("#C42B1C")), 1.1);
    private static readonly IPen PageBreakPen = new Pen(new SolidColorBrush(Color.Parse("#9CA3AF")), 1, new DashStyle([4, 4], 0));
    private static readonly IBrush PageBreakBg = new SolidColorBrush(Color.Parse("#14185ABD"));
    private static readonly IBrush PaperBrush = Brushes.White;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var vm = Workspace;
        if (vm is null) return;

        EnsureLayout(Bounds.Width);
        if (_layout is null) return;

        var layout = _layout;
        double zoom = layout.ZoomFactor;
        var ps = layout.PageSettings;
        var clip = Bounds;

        // 1. Draw paper sheets + headers/footers.
        int totalPages = layout.Pages.Count;
        var hfTypeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);
        double hfSize = Math.Max(8, 9 * FlowLayoutEngine.PtToDip * zoom);

        foreach (var pg in layout.Pages)
        {
            var sr = pg.SheetRect;
            if (sr.Bottom < -40 || sr.Top > clip.Height + 40) continue;

            // Subtle crisp paper drop shadow.
            context.DrawRectangle(new SolidColorBrush(Color.Parse("#22000000")), null,
                new Rect(sr.X + 2, sr.Y + 3, sr.Width, sr.Height));
            context.DrawRectangle(PaperBrush, PaperBorderPen, sr);

            if (!string.IsNullOrWhiteSpace(ps.HeaderText))
            {
                var hft = new FormattedText(ps.HeaderText, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, hfTypeface, hfSize, HeaderFooterBrush);
                context.DrawText(hft, new Point(pg.ContentRect.X, sr.Y + Math.Max(8, ps.HeaderMarginPt * FlowLayoutEngine.PtToDip * zoom * 0.5)));
            }

            if (!string.IsNullOrWhiteSpace(ps.FooterText) || ps.ShowPageNumbers)
            {
                double fy = sr.Bottom - Math.Max(20, ps.FooterMarginPt * FlowLayoutEngine.PtToDip * zoom);
                if (!string.IsNullOrWhiteSpace(ps.FooterText))
                {
                    var ft = new FormattedText(ps.FooterText, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, hfTypeface, hfSize, HeaderFooterBrush);
                    context.DrawText(ft, new Point(pg.ContentRect.X, fy));
                }
                if (ps.ShowPageNumbers)
                {
                    string numStr = $"Page {pg.PageIndex + 1} of {totalPages}";
                    var pt = new FormattedText(numStr, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, hfTypeface, hfSize, HeaderFooterBrush);
                    context.DrawText(pt, new Point(Math.Max(pg.ContentRect.X, pg.ContentRect.Right - pt.Width), fy));
                }
            }
        }

        // 2. Search match highlights.
        foreach (var match in vm.DetailedSearchMatches)
        {
            foreach (var r in FlowLayoutEngine.GetTextRangeRects(layout, match.BlockIndex, match.StartOffset, match.Length, match.TableRow, match.TableCol))
            {
                context.FillRectangle(SearchMatchBrush, r);
            }
        }

        // 3. Selection highlight across paragraphs/pages.
        foreach (var r in FlowLayoutEngine.GetSelectionRects(layout, vm.Selection))
        {
            context.FillRectangle(SelectionBrush, r);
        }

        // 4. Blocks (paragraphs, tables, images, page breaks, HRs).
        foreach (var b in layout.AllBlocks)
        {
            if (b.Block is FlowTableBlock tbl)
            {
                DrawTable(context, b, tbl, vm.Selection);
                continue;
            }
            if (b.Bounds.Bottom < -40 || b.Bounds.Top > clip.Height + 40) continue;

            if (b.Block is FlowPageBreakBlock)
            {
                double midY = b.Bounds.Center.Y;
                context.FillRectangle(PageBreakBg, b.Bounds);
                context.DrawLine(PageBreakPen, new Point(b.Bounds.Left, midY), new Point(b.Bounds.Right, midY));
                var label = new FormattedText("Page Break", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, hfTypeface, 9.5, HeaderFooterBrush);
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
                    context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#185ABD")), 1.5), b.Bounds.Inflate(2));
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
                var mf = new FormattedText(b.ListMarker, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, hfTypeface, Math.Max(10, 11 * FlowLayoutEngine.PtToDip * zoom), Brushes.Black);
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

        // 5. Crisp wavy red spellcheck underlines.
        foreach (var err in vm.SpellingErrors)
        {
            foreach (var r in FlowLayoutEngine.GetTextRangeRects(layout, err.BlockIndex, err.StartOffset, err.Length, err.TableRow, err.TableCol))
            {
                DrawSquiggle(context, r.Left, r.Right, r.Bottom - 2);
            }
        }

        // 6. Blinking caret & IME preedit overlay.
        if (IsFocused && _caretVisible && vm.Selection.IsEmpty)
        {
            var caret = FlowLayoutEngine.GetCaretRect(layout, vm.Selection.Active);
            if (caret != default)
            {
                context.DrawLine(CaretPen, caret.TopLeft, caret.BottomLeft);
                if (!string.IsNullOrEmpty(_preeditText))
                {
                    var pre = new FormattedText(_preeditText, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, hfTypeface, 14 * zoom, Brushes.Black);
                    var bgRect = new Rect(caret.X, caret.Y, pre.Width + 4, Math.Max(caret.Height, pre.Height));
                    context.FillRectangle(new SolidColorBrush(Color.Parse("#FFF4CE")), bgRect);
                    context.DrawText(pre, new Point(caret.X + 2, caret.Y));
                    context.DrawLine(CaretPen, new Point(caret.X, bgRect.Bottom), new Point(caret.X + pre.Width + 2, bgRect.Bottom));
                }
            }
        }
    }

    private static void DrawTable(DrawingContext context, LaidOutBlock b, FlowTableBlock tbl, FlowSelection sel)
    {
        var borderPen = new Pen(FlowTextSource.ParseBrush(tbl.BorderColorHex, Brushes.Silver), 0.8);
        foreach (var cell in b.TableCells)
        {
            if (!string.IsNullOrWhiteSpace(cell.ShadingHex))
                context.FillRectangle(FlowTextSource.ParseBrush(cell.ShadingHex, Brushes.White), cell.Bounds);
            if (sel.Active.BlockIndex == b.BlockIndex && sel.Active.TableRow == cell.Row && sel.Active.TableCol == cell.Col)
                context.FillRectangle(ActiveCellBrush, cell.Bounds);
            context.DrawRectangle(null, borderPen, cell.Bounds);
            cell.Layout.Draw(context, cell.TextBounds.TopLeft);
        }
    }

    private static void DrawSquiggle(DrawingContext context, double x1, double x2, double y)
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
        context.DrawGeometry(null, SpellSquigglePen, geo);
    }
}
