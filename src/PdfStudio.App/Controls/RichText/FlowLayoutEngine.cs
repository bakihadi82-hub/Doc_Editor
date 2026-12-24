using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.Controls.RichText;

/// <summary>
/// Paginates a <see cref="FlowDocument"/> onto physical paper sheets (Letter/A4/Legal) using
/// Avalonia TextLayout (HarfBuzz/Skia) with KeepWithNext, line-sliced multi-page paragraph flow,
/// and widow/orphan control.
/// </summary>
public static partial class FlowLayoutEngine
{
    public const double PtToDip = 96.0 / 72.0;
    public const double PageGapDip = 20.0;
    public const double CanvasPadDip = 24.0;

    public static FlowLayoutDocument BuildLayout(
        FlowDocument doc,
        double availableWidthDip,
        double zoomPercent,
        FlowLayoutCache? cache = null)
    {
        cache?.BeginBuild();
        int zoomKey = (int)Math.Round(Math.Clamp(zoomPercent, 25, 400));
        double zoom = Math.Clamp(zoomPercent, 25, 400) / 100.0;
        var ps = doc.PageSettings;
        double pageW = ps.PageWidthPt * PtToDip * zoom;
        double pageH = ps.PageHeightPt * PtToDip * zoom;
        double mL = ps.MarginLeftPt * PtToDip * zoom;
        double mR = ps.MarginRightPt * PtToDip * zoom;
        double mT = ps.MarginTopPt * PtToDip * zoom;
        double mB = ps.MarginBottomPt * PtToDip * zoom;
        double contentW = Math.Max(48, pageW - mL - mR);
        double contentH = Math.Max(48, pageH - mT - mB);
        double sheetX = Math.Max(CanvasPadDip, (availableWidthDip - pageW) * 0.5);

        var result = new FlowLayoutDocument { ZoomFactor = zoom, PageSettings = ps.Clone() };
        LaidOutPage AddPage()
        {
            int pIdx = result.Pages.Count;
            double sheetY = CanvasPadDip + pIdx * (pageH + PageGapDip);
            var sheet = new Rect(sheetX, sheetY, pageW, pageH);
            var content = new Rect(sheetX + mL, sheetY + mT, contentW, contentH);
            var lp = new LaidOutPage { PageIndex = pIdx, SheetRect = sheet, ContentRect = content };
            result.Pages.Add(lp);
            return lp;
        }

        var curPage = AddPage();
        double y = curPage.ContentRect.Y;
        var listCounters = new int[6];

        for (int bIdx = 0; bIdx < doc.Blocks.Count; bIdx++)
        {
            var block = doc.Blocks[bIdx];
            switch (block)
            {
                case FlowPageBreakBlock:
                    Array.Clear(listCounters);
                    var pbBlock = new LaidOutBlock
                    {
                        BlockIndex = bIdx,
                        BlockId = block.Id,
                        Block = block,
                        PageIndex = curPage.PageIndex,
                        Bounds = new Rect(curPage.ContentRect.X, y, contentW, 12 * zoom)
                    };
                    curPage.Blocks.Add(pbBlock);
                    result.RegisterBlock(pbBlock);
                    curPage = AddPage();
                    y = curPage.ContentRect.Y;
                    break;

                case FlowHorizontalRuleBlock:
                    Array.Clear(listCounters);
                    double hrH = 14 * zoom;
                    if (y + hrH > curPage.ContentRect.Bottom && curPage.Blocks.Count > 0)
                    {
                        curPage = AddPage();
                        y = curPage.ContentRect.Y;
                    }
                    var hrBlock = new LaidOutBlock
                    {
                        BlockIndex = bIdx,
                        BlockId = block.Id,
                        Block = block,
                        PageIndex = curPage.PageIndex,
                        Bounds = new Rect(curPage.ContentRect.X, y, contentW, hrH)
                    };
                    curPage.Blocks.Add(hrBlock);
                    result.RegisterBlock(hrBlock);
                    y += hrH;
                    break;

                case FlowImageBlock img:
                    Array.Clear(listCounters);
                    double drawW = Math.Min(contentW, Math.Max(20, img.WidthPt * PtToDip * zoom));
                    double ratio = img.WidthPt > 0 ? img.HeightPt / img.WidthPt : 0.65;
                    double drawH = Math.Min(contentH - 8, Math.Max(20, drawW * ratio));
                    if (y + drawH > curPage.ContentRect.Bottom && curPage.Blocks.Count > 0)
                    {
                        curPage = AddPage();
                        y = curPage.ContentRect.Y;
                    }
                    double imgX = img.Alignment switch
                    {
                        FlowTextAlignment.Center => curPage.ContentRect.X + (contentW - drawW) * 0.5,
                        FlowTextAlignment.Right => curPage.ContentRect.Right - drawW,
                        _ => curPage.ContentRect.X
                    };
                    Bitmap? bmp = null;
                    if (cache is not null && img.ImageBytes.Length > 0)
                    {
                        var imgKey = new ImageCacheKey(img.Id, img.ImageBytes.Length);
                        if (!cache.TryGetImage(imgKey, out bmp))
                        {
                            bmp = TryDecodeBitmap(img.ImageBytes);
                            if (bmp is not null) cache.StoreImage(imgKey, bmp);
                        }
                    }
                    else
                    {
                        bmp = TryDecodeBitmap(img.ImageBytes);
                        if (bmp is not null) result.Track(bmp);
                    }
                    var imgBlock = new LaidOutBlock
                    {
                        BlockIndex = bIdx,
                        BlockId = block.Id,
                        Block = block,
                        PageIndex = curPage.PageIndex,
                        Bounds = new Rect(imgX, y, drawW, drawH),
                        DecodedImage = bmp
                    };
                    curPage.Blocks.Add(imgBlock);
                    result.RegisterBlock(imgBlock);
                    y += drawH + 8 * zoom;
                    break;

                case FlowTableBlock tbl:
                    Array.Clear(listCounters);
                    var laidTable = LayoutTable(bIdx, tbl, doc.StyleSheet, curPage, ref y, contentW, zoom, zoomKey, result, cache, AddPage, out curPage);
                    result.RegisterBlock(laidTable);
                    y += 8 * zoom;
                    break;

                case FlowParagraphBlock para:
                    curPage = LayoutParagraph(bIdx, para, doc.StyleSheet, curPage, ref y, contentW, zoom, zoomKey, listCounters, result, cache, AddPage);
                    break;
            }
        }

        double totalW = Math.Max(availableWidthDip, pageW + CanvasPadDip * 2);
        double totalH = result.Pages.Count > 0 ? result.Pages[^1].SheetRect.Bottom + CanvasPadDip : pageH + CanvasPadDip * 2;
        result.TotalSize = new Size(totalW, totalH);
        return result;
    }

    private static LaidOutPage LayoutParagraph(
        int bIdx,
        FlowParagraphBlock para,
        FlowStyleSheet styles,
        LaidOutPage curPage,
        ref double y,
        double contentW,
        double zoom,
        int zoomKey,
        int[] listCounters,
        FlowLayoutDocument result,
        FlowLayoutCache? cache,
        Func<LaidOutPage> addPage)
    {
        string? marker = null;
        if (para.ListKind == FlowListKind.Bullet)
        {
            marker = (para.ListLevel % 3) switch { 1 => "◦", 2 => "▪", _ => "•" };
            Array.Clear(listCounters);
        }
        else if (para.ListKind == FlowListKind.Numbered)
        {
            int lvl = Math.Clamp(para.ListLevel, 0, 5);
            listCounters[lvl]++;
            for (int k = lvl + 1; k < 6; k++) listCounters[k] = 0;
            marker = $"{listCounters[lvl]}.";
        }
        else Array.Clear(listCounters);

        var style = styles.Resolve(para.StyleId);
        double listIndent = para.ListKind != FlowListKind.None ? 18.0 * (Math.Clamp(para.ListLevel, 0, 5) + 1) * PtToDip * zoom : 0;
        double leftInd = Math.Max(style.LeftIndentPt, para.LeftIndentPt) * PtToDip * zoom + listIndent;
        double rightInd = Math.Max(0, para.RightIndentPt) * PtToDip * zoom;
        double firstInd = para.FirstLineIndentPt * PtToDip * zoom;
        double textW = Math.Max(40, contentW - leftInd - rightInd);
        double spaceBefore = (para.SpaceBeforePt > 0 ? para.SpaceBeforePt : style.SpaceBeforePt) * PtToDip * zoom;
        double spaceAfter = (para.SpaceAfterPt > 0 ? para.SpaceAfterPt : style.SpaceAfterPt) * PtToDip * zoom;

        double baseSize = (para.Runs.FirstOrDefault()?.FontSizePt ?? style.FontSizePt) * PtToDip * zoom;
        double lineHeight = baseSize * Math.Max(1.0, para.LineSpacing) * 1.18;

        TextLayout tl;
        if (cache is not null)
        {
            var pKey = new ParagraphCacheKey(
                para.Id,
                para.ContentRevision,
                (int)Math.Round(textW * 2.0),
                zoomKey,
                para.StyleId,
                (int)Math.Round(firstInd * 2.0),
                (int)Math.Round(lineHeight * 2.0),
                para.Alignment);
            if (!cache.TryGetParagraph(pKey, out tl))
            {
                var source = new FlowTextSource(para, styles, zoom);
                var defaultRunProps = FlowTextSource.BuildRunProps(new FlowRun(), style, zoom);
                var paraProps = new GenericTextParagraphProperties(
                    FlowDirection.LeftToRight,
                    FlowTextSource.ToAvaloniaAlignment(para.Alignment),
                    firstLineInParagraph: true,
                    alwaysCollapsible: false,
                    defaultRunProps,
                    TextWrapping.Wrap,
                    lineHeight,
                    indent: firstInd,
                    letterSpacing: 0);
                tl = new TextLayout(source, paraProps, TextTrimming.None, textW, double.PositiveInfinity, 0);
                cache.StoreParagraph(pKey, tl);
            }
        }
        else
        {
            var source = new FlowTextSource(para, styles, zoom);
            var defaultRunProps = FlowTextSource.BuildRunProps(new FlowRun(), style, zoom);
            var paraProps = new GenericTextParagraphProperties(
                FlowDirection.LeftToRight,
                FlowTextSource.ToAvaloniaAlignment(para.Alignment),
                firstLineInParagraph: true,
                alwaysCollapsible: false,
                defaultRunProps,
                TextWrapping.Wrap,
                lineHeight,
                indent: firstInd,
                letterSpacing: 0);
            tl = new TextLayout(source, paraProps, TextTrimming.None, textW, double.PositiveInfinity, 0);
            result.Track(tl);
        }
        double totalH = Math.Max(lineHeight, tl.Height);
        bool keepWithNext = para.KeepWithNext || style.KeepWithNext;
        double keepExtra = keepWithNext ? lineHeight * 1.6 : 0;
        int totalLines = tl.TextLines.Count;

        // KeepWithNext or single-line paragraph moves cleanly to the next page.
        if (keepWithNext || totalLines <= 1)
        {
            if (y + spaceBefore + totalH + keepExtra > curPage.ContentRect.Bottom && curPage.Blocks.Count > 0)
            {
                curPage = addPage();
                y = curPage.ContentRect.Y;
            }

            y += spaceBefore;
            AddParagraphSlice(result, curPage, bIdx, para, style, tl, 0, totalLines, y, totalH, contentW, leftInd, textW, firstInd, marker, lineHeight, zoom);
            y += totalH + spaceAfter;
            return curPage;
        }

        // Multi-line paragraph slicing with widow/orphan control.
        int lineIdx = 0;
        while (lineIdx < totalLines)
        {
            double effectiveBefore = lineIdx == 0 ? spaceBefore : 0;
            double availableH = curPage.ContentRect.Bottom - (y + effectiveBefore);
            int fitCount = 0;
            double sliceH = 0;
            for (int li = lineIdx; li < totalLines; li++)
            {
                double lh = tl.TextLines[li].Height;
                if (fitCount > 0 && sliceH + lh > availableH) break;
                if (fitCount == 0 && lh > availableH && curPage.Blocks.Count > 0) break;
                sliceH += lh;
                fitCount++;
            }

            int remainingAfter = totalLines - (lineIdx + fitCount);

            // Orphan control: avoid leaving only 1 line at the bottom of a page.
            if (fitCount < 2 && remainingAfter > 0 && curPage.Blocks.Count > 0)
            {
                curPage = addPage();
                y = curPage.ContentRect.Y;
                continue;
            }

            // Widow control: avoid leaving only 1 line on the next page when we can pull a line forward.
            if (remainingAfter == 1 && fitCount >= 3)
            {
                fitCount--;
                sliceH -= tl.TextLines[lineIdx + fitCount].Height;
            }

            if (fitCount == 0)
            {
                fitCount = 1;
                sliceH = tl.TextLines[lineIdx].Height;
            }

            y += effectiveBefore;
            string? sliceMarker = lineIdx == 0 ? marker : null;
            int sliceEnd = lineIdx + fitCount;
            AddParagraphSlice(result, curPage, bIdx, para, style, tl, lineIdx, sliceEnd, y, Math.Max(lineHeight, sliceH), contentW, leftInd, textW, lineIdx == 0 ? firstInd : 0, sliceMarker, lineHeight, zoom);
            y += Math.Max(lineHeight, sliceH);
            lineIdx = sliceEnd;

            if (lineIdx < totalLines)
            {
                curPage = addPage();
                y = curPage.ContentRect.Y;
            }
        }

        y += spaceAfter;
        return curPage;
    }

    private static void AddParagraphSlice(
        FlowLayoutDocument result,
        LaidOutPage page,
        int bIdx,
        FlowParagraphBlock para,
        FlowParagraphStyle style,
        TextLayout tl,
        int sliceStart,
        int sliceEnd,
        double y,
        double sliceH,
        double contentW,
        double leftInd,
        double textW,
        double firstInd,
        string? marker,
        double lineHeight,
        double zoom)
    {
        var tRect = new Rect(page.ContentRect.X + leftInd, y, textW, sliceH);
        var mRect = !string.IsNullOrEmpty(marker)
            ? new Rect(tRect.X - 20 * zoom, y, 16 * zoom, lineHeight)
            : default;
        var pBlock = new LaidOutBlock
        {
            BlockIndex = bIdx,
            BlockId = para.Id,
            Block = para,
            PageIndex = page.PageIndex,
            Bounds = new Rect(page.ContentRect.X, y, contentW, sliceH),
            TextBounds = tRect,
            TextLayout = tl,
            ListMarker = marker,
            ListMarkerRect = mRect,
            ShadingHex = para.ShadingHex ?? style.ShadingHex,
            BorderLeftHex = style.BorderLeftHex,
            BorderBottomHex = sliceEnd >= tl.TextLines.Count ? para.BorderBottomHex : null,
            FirstLineIndentDip = firstInd,
            SliceStartLine = sliceStart,
            SliceEndLine = sliceEnd
        };
        page.Blocks.Add(pBlock);
        result.RegisterBlock(pBlock);
    }

    private static LaidOutBlock LayoutTable(
        int bIdx,
        FlowTableBlock tbl,
        FlowStyleSheet styles,
        LaidOutPage curPage,
        ref double y,
        double contentW,
        double zoom,
        int zoomKey,
        FlowLayoutDocument result,
        FlowLayoutCache? cache,
        Func<LaidOutPage> addPage,
        out LaidOutPage endPage)
    {
        int cols = Math.Max(1, tbl.ColumnCount);
        double colW = contentW / cols;
        double pad = 5 * zoom;
        double tableTop = y;
        var rootBlock = new LaidOutBlock
        {
            BlockIndex = bIdx,
            BlockId = tbl.Id,
            Block = tbl,
            PageIndex = curPage.PageIndex,
            Bounds = new Rect(curPage.ContentRect.X, y, contentW, 24 * zoom)
        };

        for (int r = 0; r < tbl.Rows.Count; r++)
        {
            var row = tbl.Rows[r];
            var cellLayouts = new List<(FlowTableCell Cell, TextLayout Layout, double Height)>();
            double rowH = 22 * zoom;

            for (int c = 0; c < cols; c++)
            {
                var cell = c < row.Cells.Count ? row.Cells[c] : new FlowTableCell();
                var p = cell.Paragraphs.FirstOrDefault() ?? new FlowParagraphBlock();
                string cellText = cell.Text;
                double cellTextW = Math.Max(20, colW - pad * 2);
                TextLayout tl;
                if (cache is not null)
                {
                    var cKey = new TableCellCacheKey(tbl.Id, r, c, cellText, p.StyleId, (int)Math.Round(cellTextW * 2.0), zoomKey);
                    if (!cache.TryGetTableCell(cKey, out tl))
                    {
                        var cellPara = new FlowParagraphBlock { StyleId = p.StyleId, Runs = [new FlowRun { Text = cellText }] };
                        var src = new FlowTextSource(cellPara, styles, zoom * 0.92);
                        var defProps = FlowTextSource.BuildRunProps(new FlowRun(), styles.Resolve(FlowStyleIds.Normal), zoom * 0.92);
                        var pp = new GenericTextParagraphProperties(FlowDirection.LeftToRight, TextAlignment.Left, true, false, defProps, TextWrapping.Wrap, 15 * zoom, 0, 0);
                        tl = new TextLayout(src, pp, TextTrimming.None, cellTextW, double.PositiveInfinity, 0);
                        cache.StoreTableCell(cKey, tl);
                    }
                }
                else
                {
                    var cellPara = new FlowParagraphBlock { StyleId = p.StyleId, Runs = [new FlowRun { Text = cellText }] };
                    var src = new FlowTextSource(cellPara, styles, zoom * 0.92);
                    var defProps = FlowTextSource.BuildRunProps(new FlowRun(), styles.Resolve(FlowStyleIds.Normal), zoom * 0.92);
                    var pp = new GenericTextParagraphProperties(FlowDirection.LeftToRight, TextAlignment.Left, true, false, defProps, TextWrapping.Wrap, 15 * zoom, 0, 0);
                    tl = new TextLayout(src, pp, TextTrimming.None, cellTextW, double.PositiveInfinity, 0);
                    result.Track(tl);
                }
                double h = Math.Max(18 * zoom, tl.Height + pad * 2);
                rowH = Math.Max(rowH, h);
                cellLayouts.Add((cell, tl, h));
            }

            if (y + rowH > curPage.ContentRect.Bottom && curPage.Blocks.Count > 0)
            {
                curPage = addPage();
                y = curPage.ContentRect.Y;
            }

            for (int c = 0; c < cols; c++)
            {
                var (cell, tl, _) = cellLayouts[c];
                var cellRect = new Rect(curPage.ContentRect.X + c * colW, y, colW, rowH);
                var textRect = new Rect(cellRect.X + pad, cellRect.Y + pad, Math.Max(8, colW - pad * 2), Math.Max(8, rowH - pad * 2));
                rootBlock.TableCells.Add(new LaidOutTableCell
                {
                    Row = r,
                    Col = c,
                    Bounds = cellRect,
                    TextBounds = textRect,
                    Text = cell.Text,
                    ShadingHex = cell.ShadingHex,
                    Layout = tl
                });
            }

            y += rowH;
        }

        curPage.Blocks.Add(rootBlock);
        endPage = curPage;
        double bottom = rootBlock.TableCells.Count > 0 ? rootBlock.TableCells.Max(c => c.Bounds.Bottom) : tableTop + 24;
        var finalBlock = new LaidOutBlock
        {
            BlockIndex = rootBlock.BlockIndex,
            BlockId = rootBlock.BlockId,
            Block = rootBlock.Block,
            PageIndex = rootBlock.PageIndex,
            Bounds = new Rect(rootBlock.Bounds.X, tableTop, contentW, Math.Max(24, bottom - tableTop))
        };
        finalBlock.TableCells.AddRange(rootBlock.TableCells);
        return finalBlock;
    }

    private static Bitmap? TryDecodeBitmap(byte[] bytes)
    {
        if (bytes.Length == 0) return null;
        try { using var ms = new MemoryStream(bytes, writable: false); return new Bitmap(ms); }
        catch { return null; }
    }
}
