using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PdfStudio.App.Services;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Formats.Pptx;
using PdfStudio.Core.Printing;
using PdfStudio.Rendering.Pdfium;
using SkiaSharp;
using Xunit;

namespace PdfStudio.Tests;

public sealed class Phase4DesktopEssentialsTests
{
    private static string CreateTempDir(string prefix)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"PdfStudioP4_{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static SKBitmap CreateSampleBitmap(int w = 48, int h = 32)
    {
        var bmp = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(new SKColor(0x18, 0x5A, 0xBD));
        canvas.Flush();
        return bmp;
    }

    private static string CreateSamplePdf(string path, int pageCount = 3)
    {
        using var doc = new PdfSharpCore.Pdf.PdfDocument();
        for (int i = 0; i < pageCount; i++)
        {
            var page = doc.AddPage();
            page.Width = PdfSharpCore.Drawing.XUnit.FromPoint(612);
            page.Height = PdfSharpCore.Drawing.XUnit.FromPoint(792);
            using var gfx = PdfSharpCore.Drawing.XGraphics.FromPdfPage(page);
            gfx.DrawString($"Sample Page {i + 1}", new PdfSharpCore.Drawing.XFont("Arial", 16), PdfSharpCore.Drawing.XBrushes.Black, 60, 80);
        }
        doc.Save(path);
        return path;
    }

    private sealed class FakePrintService : IPrintService
    {
        public List<PrintSettings> CapturedSettings { get; } = [];
        public string? LastDocumentName { get; private set; }
        public int PrintersCalls { get; private set; }

        public IReadOnlyList<string> GetInstalledPrinters()
        {
            PrintersCalls++;
            return ["Office LaserJet", "Microsoft Print to PDF"];
        }

        public string GetDefaultPrinterName() => "Microsoft Print to PDF";

        public Task<PrintResult> PrintAsync(
            IPrintableDocument document,
            PrintSettings settings,
            IProgress<(int Current, int Total)>? progress = null,
            CancellationToken ct = default)
        {
            LastDocumentName = document.DocumentName;
            CapturedSettings.Add(settings);
            if (!PageRangeParser.TryParseZeroBasedPages(settings.PageRangeSpec, document.PageCount, settings.CurrentPageOneBased, out var pages, out string? error))
            {
                return Task.FromResult(new PrintResult(false, 0, error ?? "Invalid range"));
            }
            int total = pages.Count * settings.Copies;
            progress?.Report((total, total));
            return Task.FromResult(new PrintResult(true, total, $"Printed {total} pages"));
        }
    }

    [Fact]
    public void PageRangeParser_ParsesValidAndRejectsInvalidSpecs()
    {
        Assert.True(PageRangeParser.TryParseZeroBasedPages("All", 5, 2, out var all, out var err));
        Assert.Null(err);
        Assert.Equal([0, 1, 2, 3, 4], all);

        Assert.True(PageRangeParser.TryParseZeroBasedPages("", 3, 1, out var empty, out _));
        Assert.Equal([0, 1, 2], empty);

        Assert.True(PageRangeParser.TryParseZeroBasedPages("Current", 5, 3, out var cur, out _));
        Assert.Equal([2], cur);

        Assert.True(PageRangeParser.TryParseZeroBasedPages("3", 5, 1, out var single, out _));
        Assert.Equal([2], single);

        Assert.True(PageRangeParser.TryParseZeroBasedPages("1-3", 5, 1, out var range, out _));
        Assert.Equal([0, 1, 2], range);

        Assert.True(PageRangeParser.TryParseZeroBasedPages("3-1", 5, 1, out var reversed, out _));
        Assert.Equal([0, 1, 2], reversed);

        Assert.True(PageRangeParser.TryParseZeroBasedPages("4-", 6, 1, out var openEnd, out _));
        Assert.Equal([3, 4, 5], openEnd);

        Assert.True(PageRangeParser.TryParseZeroBasedPages("1-2, 4, 2-3, 6-7", 8, 1, out var combo, out _));
        Assert.Equal([0, 1, 2, 3, 5, 6], combo);

        Assert.False(PageRangeParser.TryParseZeroBasedPages("0", 5, 1, out _, out var e1));
        Assert.NotNull(e1);
        Assert.False(PageRangeParser.TryParseZeroBasedPages("6", 5, 1, out _, out var e2));
        Assert.NotNull(e2);
        Assert.False(PageRangeParser.TryParseZeroBasedPages("abc", 5, 1, out _, out var e3));
        Assert.NotNull(e3);
        Assert.False(PageRangeParser.TryParseZeroBasedPages("-", 5, 1, out _, out var e4));
        Assert.NotNull(e4);
    }

    [AvaloniaFact]
    public async Task AllSixWorkspaces_ExposeWorkingPrintableDocument()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Printable");
        string pdfPath = CreateSamplePdf(Path.Combine(dir, "doc.pdf"), 2);
        try
        {
            // 1. PDF
            var pdfWs = new PdfWorkspaceViewModel(pdfPath);
            await using (var engine = new PdfiumRenderEngine())
            {
                var pages = await engine.OpenAsync(pdfPath, ct: ct);
                pdfWs.EditPlan.ResetFromPages(pages);
                var pdfPrintable = Assert.IsAssignableFrom<IPrintableDocument>(pdfWs.GetPrintableDocument());
                if (pdfPrintable is IAsyncDisposable pd)
                {
                    await using (pd)
                    {
                        using SKBitmap bmp = await pdfPrintable.RenderPageForPrintAsync(0, dpi: 96, ct);
                        Assert.True(pdfPrintable.PageCount == 2);
                        Assert.True(pdfPrintable.GetPageSizePoints(0).WidthPoints > 0);
                        Assert.True(bmp.Width > 0 && bmp.Height > 0);
                    }
                }
            }

            // 2. RichDoc
            var richWs = new RichDocWorkspaceViewModel(Path.Combine(dir, "notes.docx"));
            var flow = new FlowDocument();
            flow.Blocks.Add(new FlowParagraphBlock { PlainText = "Printable paragraph text." });
            richWs.LoadFromFlowDocument(flow);
            await VerifyExportBackedPrintableAsync(richWs.GetPrintableDocument(), ct);

            // 3. Spreadsheet
            var sheetWs = new SpreadsheetWorkspaceViewModel(Path.Combine(dir, "data.xlsx"));
            var wb = new SpreadsheetWorkbookData();
            var sheet = new SpreadsheetSheetData { Name = "Sales" };
            sheet.Rows.Add(["Item", "Qty"]);
            sheet.Rows.Add(["Pens", "12"]);
            wb.Sheets.Add(sheet);
            sheetWs.LoadFromWorkbook(wb);
            await VerifyExportBackedPrintableAsync(sheetWs.GetPrintableDocument(), ct);

            // 4. Markdown
            var mdWs = new MarkdownTextWorkspaceViewModel(Path.Combine(dir, "readme.md"));
            mdWs.SetInitialText("# Printable Heading\n\nBody text line.");
            await VerifyExportBackedPrintableAsync(mdWs.GetPrintableDocument(), ct);

            // 5. Image
            var imgWs = new ImageWorkspaceViewModel(Path.Combine(dir, "photo.png"));
            using (var sample = CreateSampleBitmap(64, 48))
            {
                imgWs.LoadBitmap(sample);
            }
            var imgPrintable = Assert.IsAssignableFrom<IPrintableDocument>(imgWs.GetPrintableDocument());
            using (SKBitmap bmp = await imgPrintable.RenderPageForPrintAsync(0, dpi: 96, ct))
            {
                Assert.Equal(1, imgPrintable.PageCount);
                Assert.True(imgPrintable.GetPageSizePoints(0).WidthPoints > imgPrintable.GetPageSizePoints(0).HeightPoints);
                Assert.True(bmp.Width > 0 && bmp.Height > 0);
            }
            (imgPrintable as IDisposable)?.Dispose();
            await imgWs.DisposeAsync();

            // 6. Presentation
            var presWs = new PresentationWorkspaceViewModel(Path.Combine(dir, "deck.pptx"));
            var deck = new PptxPresentationData { SlideWidthPx = 960, SlideHeightPx = 540 };
            deck.Slides.Add(new PptxSlideData { Title = "Slide One" });
            presWs.LoadDeck(deck);
            var presPrintable = Assert.IsAssignableFrom<IPrintableDocument>(presWs.GetPrintableDocument());
            using (SKBitmap bmp = await presPrintable.RenderPageForPrintAsync(0, dpi: 96, ct))
            {
                Assert.Equal(1, presPrintable.PageCount);
                Assert.True(presPrintable.GetPageSizePoints(0).WidthPoints > 0);
                Assert.True(bmp.Width > 0 && bmp.Height > 0);
            }
            await presWs.DisposeAsync();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static async Task VerifyExportBackedPrintableAsync(IPrintableDocument? printable, CancellationToken ct)
    {
        var exportBacked = Assert.IsType<PdfExportBackedPrintableDocument>(printable);
        await using (exportBacked)
        {
            await exportBacked.EnsureInitializedAsync(ct);
            Assert.True(exportBacked.PageCount >= 1);
            var (w, h) = exportBacked.GetPageSizePoints(0);
            Assert.True(w > 0 && h > 0);
            using SKBitmap bmp = await exportBacked.RenderPageForPrintAsync(0, dpi: 96, ct);
            Assert.True(bmp.Width > 0 && bmp.Height > 0);
        }
    }

    [AvaloniaFact]
    public async Task PrintPreviewViewModel_DrivesSettingsValidationAndPrintExecution()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakePrintService();
        await using var previewVm = new PrintPreviewViewModel(fake);

        Assert.Equal("Microsoft Print to PDF", previewVm.SelectedPrinter);
        Assert.Equal(2, previewVm.InstalledPrinters.Count);

        var deck = new PptxPresentationData { SlideWidthPx = 960, SlideHeightPx = 540 };
        deck.Slides.Add(new PptxSlideData { Title = "S1" });
        deck.Slides.Add(new PptxSlideData { Title = "S2" });
        deck.Slides.Add(new PptxSlideData { Title = "S3" });
        await using var presWs = new PresentationWorkspaceViewModel("deck.pptx");
        presWs.LoadDeck(deck);

        await previewVm.LoadForWorkspaceAsync(presWs, currentPageOneBased: 1, ct);
        Assert.Equal(3, previewVm.TotalPages);
        Assert.Equal("Page 1 of 3", previewVm.PreviewPageLabel);
        Assert.NotNull(previewVm.PreviewBitmap);

        await previewVm.NextPreviewPageCommand.ExecuteAsync(null);
        Assert.Equal("Page 2 of 3", previewVm.PreviewPageLabel);

        previewVm.PageRangeMode = "Custom Range";
        previewVm.CustomPageRange = "99";
        Assert.True(previewVm.HasPageRangeError);
        Assert.False(previewVm.CanPrint);

        previewVm.CustomPageRange = "1, 3";
        Assert.False(previewVm.HasPageRangeError);
        Assert.True(previewVm.CanPrint);

        previewVm.CopiesValue = 2;
        previewVm.Orientation = "Landscape";
        previewVm.FitToPage = true;
        await previewVm.ExecutePrintCommand.ExecuteAsync(null);

        Assert.Single(fake.CapturedSettings);
        Assert.Equal("deck.pptx", fake.LastDocumentName);
        Assert.Equal(2, fake.CapturedSettings[0].Copies);
        Assert.Equal("1, 3", fake.CapturedSettings[0].PageRangeSpec);
        Assert.Equal(PrintOrientation.Landscape, fake.CapturedSettings[0].Orientation);
        Assert.Contains("Printed 4 pages", previewVm.PrintStatusMessage);
    }

    [Fact]
    public async Task AutoSaveRecoveryService_SnapshotsDiscoversRestoresAndCleansUp()
    {
        var ct = TestContext.Current.CancellationToken;
        string root = CreateTempDir("Recovery");
        string docsDir = CreateTempDir("RecoveryDocs");
        try
        {
            var crashedSession = new AutoSaveRecoveryService(root, "session-crashed");
            var mdWs = new MarkdownTextWorkspaceViewModel(Path.Combine(docsDir, "draft.md"));
            mdWs.SetInitialText("Recovered markdown body");
            mdWs.IsDirty = true;

            var richWs = new RichDocWorkspaceViewModel(Path.Combine(docsDir, "memo.docx"));
            var flow = new FlowDocument();
            flow.Blocks.Add(new FlowParagraphBlock { PlainText = "Recovered rich doc line" });
            richWs.LoadFromFlowDocument(flow);
            richWs.IsDirty = true;

            var sheetWs = new SpreadsheetWorkspaceViewModel(Path.Combine(docsDir, "budget.xlsx"));
            var wb = new SpreadsheetWorkbookData();
            var sh = new SpreadsheetSheetData { Name = "Q1" };
            sh.Rows.Add(["Category", "Amount"]);
            sh.Rows.Add(["Hosting", "250"]);
            wb.Sheets.Add(sh);
            sheetWs.LoadFromWorkbook(wb);
            sheetWs.IsDirty = true;

            int written = await crashedSession.SnapshotDirtyTabsAsync([mdWs, richWs, sheetWs], ct: ct);
            Assert.Equal(3, written);

            // Simulate next launch without MarkCleanShutdown() on crashedSession
            var newSession = new AutoSaveRecoveryService(root, "session-next");
            await using var vm = new MainWindowViewModel(new PdfiumRenderEngine(), settingsFilePath: Path.Combine(docsDir, "settings.json"));
            vm.ConfigureRecoveryService(newSession);
            vm.CheckForRecoverableDrafts();

            Assert.True(vm.IsRecoveryBannerVisible);
            Assert.Equal(3, vm.RecoveredDrafts.Count);

            await vm.RestoreAllRecoveredDraftsCommand.ExecuteAsync(null);
            Assert.False(vm.IsRecoveryBannerVisible);
            Assert.Equal(3, vm.OpenTabs.Count);
            Assert.All(vm.OpenTabs, t => Assert.True(t.IsDirty));

            var restoredMd = Assert.Single(vm.OpenTabs.OfType<MarkdownTextWorkspaceViewModel>());
            Assert.Contains("Recovered markdown body", restoredMd.TextContent);

            var restoredRich = Assert.Single(vm.OpenTabs.OfType<RichDocWorkspaceViewModel>());
            Assert.Contains(restoredRich.Document.Blocks, b => b.GetPlainText().Contains("Recovered rich doc line"));

            var restoredSheet = Assert.Single(vm.OpenTabs.OfType<SpreadsheetWorkspaceViewModel>());
            Assert.Equal("Hosting", restoredSheet.Sheets[0].Rows[1][0]);

            // Clean shutdown removes current session directory
            newSession.MarkCleanShutdown();
            Assert.Empty(newSession.FindRecoverableDrafts());
        }
        finally
        {
            Directory.Delete(root, true);
            Directory.Delete(docsDir, true);
        }
    }

    [AvaloniaFact]
    public async Task GlobalFindReplaceAndGoTo_SupportMatchCaseWholeWordRegexAndNavigation()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Search");
        try
        {
            await using var vm = new MainWindowViewModel(new PdfiumRenderEngine(), settingsFilePath: Path.Combine(dir, "settings.json"));

            // Markdown: MatchCase, WholeWord, Regex with $1 group replace, invalid regex error, Go To Line
            var md = new MarkdownTextWorkspaceViewModel(Path.Combine(dir, "test.md"));
            md.SetInitialText("cat Cat scatter\nitem-12\nitem-34\nline4\nline5");
            md.IsLoaded = true;
            vm.OpenTabs.Add(md);
            await vm.ActivateWorkspaceAsync(md, ct);

            vm.SearchMatchCase = true;
            vm.SearchWholeWord = true;
            await vm.RunSearchAsync("cat");
            Assert.Equal(1, vm.TotalSearchMatches);

            vm.SearchMatchCase = false;
            await vm.RunSearchAsync("cat");
            Assert.Equal(2, vm.TotalSearchMatches);

            vm.SearchWholeWord = false;
            vm.SearchUseRegex = true;
            await vm.RunSearchAsync("[unclosed");
            Assert.True(vm.HasSearchValidationError);
            Assert.Equal(0, vm.TotalSearchMatches);

            vm.SearchQuery = @"item-(\d+)";
            vm.ReplaceQuery = "id:$1";
            await vm.RunSearchAsync(vm.SearchQuery);
            Assert.False(vm.HasSearchValidationError);
            Assert.Equal(2, vm.TotalSearchMatches);

            await vm.ReplaceAllMatchesCommand.ExecuteAsync(null);
            Assert.Contains("id:12", md.TextContent);
            Assert.Contains("id:34", md.TextContent);

            // Go To Line on Markdown
            vm.BeginPageJumpCommand.Execute(null);
            Assert.Contains("Line", vm.GoToPromptLabel);
            vm.PageJumpInput = "4";
            vm.CommitPageJumpCommand.Execute(null);
            Assert.Equal(4, md.CaretLine);

            // Go To Slide on Presentation
            var pres = new PresentationWorkspaceViewModel(Path.Combine(dir, "deck.pptx"));
            var deck = new PptxPresentationData { SlideWidthPx = 960, SlideHeightPx = 540 };
            deck.Slides.Add(new PptxSlideData { Title = "Alpha" });
            deck.Slides.Add(new PptxSlideData { Title = "Beta" });
            deck.Slides.Add(new PptxSlideData { Title = "Gamma" });
            pres.LoadDeck(deck);
            pres.IsLoaded = true;
            vm.OpenTabs.Add(pres);
            await vm.ActivateWorkspaceAsync(pres, ct);
            vm.BeginPageJumpCommand.Execute(null);
            Assert.Contains("Slide", vm.GoToPromptLabel);
            vm.PageJumpInput = "3";
            vm.CommitPageJumpCommand.Execute(null);
            Assert.Equal(2, pres.CurrentSlideIndex);

            // Go To Page on RichDoc
            var rich = new RichDocWorkspaceViewModel(Path.Combine(dir, "doc.docx"));
            var flow = new FlowDocument();
            flow.Blocks.Add(new FlowParagraphBlock { PlainText = "Page one" });
            rich.LoadFromFlowDocument(flow);
            rich.UpdatePageCounts(1, 5);
            rich.IsLoaded = true;
            vm.OpenTabs.Add(rich);
            await vm.ActivateWorkspaceAsync(rich, ct);
            vm.BeginPageJumpCommand.Execute(null);
            Assert.Contains("Page", vm.GoToPromptLabel);
            vm.PageJumpInput = "4";
            vm.CommitPageJumpCommand.Execute(null);
            Assert.Equal(4, rich.CurrentPage);

            // Go To Page on PDF
            string pdfPath = CreateSamplePdf(Path.Combine(dir, "multi.pdf"), 4);
            await vm.LoadFileAsync(pdfPath);
            vm.BeginPageJumpCommand.Execute(null);
            Assert.Contains("Page", vm.GoToPromptLabel);
            vm.PageJumpInput = "3";
            vm.CommitPageJumpCommand.Execute(null);
            Assert.Equal(3, vm.CurrentPage);

            // Silence unused warning
            _ = ct;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void WindowBoundsHelper_PreservesVisibleAndRecentersOffScreenWindows()
    {
        var primary = new PixelRect(0, 0, 1920, 1040);
        var secondary = new PixelRect(1920, 0, 1920, 1040);
        var minSize = new PixelSize(960, 620);

        // Visible window on secondary monitor stays on secondary monitor
        var onSecondary = new PixelRect(2100, 100, 1280, 800);
        var kept = WindowBoundsHelper.ValidateAndClampBounds(onSecondary, [primary, secondary], minSize);
        Assert.Equal(onSecondary, kept);

        // Secondary monitor disconnected -> recentered onto primary
        var recentered = WindowBoundsHelper.ValidateAndClampBounds(onSecondary, [primary], minSize);
        Assert.Equal(320, recentered.X);
        Assert.Equal(120, recentered.Y);
        Assert.Equal(1280, recentered.Width);
        Assert.Equal(800, recentered.Height);

        // Oversized window clamped to working area
        var smallMonitor = new PixelRect(0, 0, 1280, 720);
        var huge = new PixelRect(10, 10, 2200, 1400);
        var clamped = WindowBoundsHelper.ValidateAndClampBounds(huge, [smallMonitor], minSize);
        Assert.Equal(1280, clamped.Width);
        Assert.Equal(720, clamped.Height);
    }

    [Fact]
    public async Task AppExitUnsavedConfirmation_HandlesCancelDiscardAndSaveAll()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("ExitPrompt");
        string mdPath = Path.Combine(dir, "unsaved.md");
        File.WriteAllText(mdPath, "initial");
        try
        {
            await using var vm = new MainWindowViewModel(new PdfiumRenderEngine(), settingsFilePath: Path.Combine(dir, "settings.json"));
            vm.PromptOnDirtyTabClose = true;
            bool closeRequested = false;
            vm.RequestConfirmedWindowClose += () => closeRequested = true;

            var md = new MarkdownTextWorkspaceViewModel(mdPath);
            md.SetInitialText("updated text");
            md.IsDirty = true;
            md.IsLoaded = true;
            vm.OpenTabs.Add(md);
            await vm.ActivateWorkspaceAsync(md, ct);

            // Prompt triggers
            Assert.True(vm.TryPromptAppExit());
            Assert.True(vm.IsAppExitModalOpen);
            Assert.Single(vm.DirtyTabsForExit);

            // Cancel keeps app open
            vm.CancelAppExitCommand.Execute(null);
            Assert.False(vm.IsAppExitModalOpen);
            Assert.False(closeRequested);

            // Save All persists dirty tab and triggers close
            Assert.True(vm.TryPromptAppExit());
            await vm.ConfirmSaveAllAndExitCommand.ExecuteAsync(null);
            Assert.True(closeRequested);
            Assert.False(md.IsDirty);
            Assert.Equal("updated text", File.ReadAllText(mdPath));

            // Discard triggers close immediately without clearing IsDirty
            closeRequested = false;
            md.IsDirty = true;
            Assert.True(vm.TryPromptAppExit());
            vm.ConfirmDiscardAllAndExitCommand.Execute(null);
            Assert.True(closeRequested);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public async Task HeadlessStress_OpenAndClose20MixedFormatTabs_DisposesCleanly()
    {
        string dir = CreateTempDir("Stress20");
        string pdfPath = CreateSamplePdf(Path.Combine(dir, "s.pdf"), 2);
        string mdPath = Path.Combine(dir, "s.md");
        string xlsxPath = Path.Combine(dir, "s.xlsx");
        string docxPath = Path.Combine(dir, "s.docx");
        string pngPath = Path.Combine(dir, "s.png");

        File.WriteAllText(mdPath, "# Stress\nHello world.");
        using (var bmp = CreateSampleBitmap(32, 32))
        {
            await ImageDocumentService.SaveAtomicAsync(pngPath, bmp);
        }
        var wb = new SpreadsheetWorkbookData();
        var sh = new SpreadsheetSheetData { Name = "Data" };
        sh.Rows.Add(["A", "B"]);
        sh.Rows.Add(["1", "2"]);
        wb.Sheets.Add(sh);
        await SpreadsheetService.SaveAtomicAsync(null, xlsxPath, wb);

        var flow = new FlowDocument();
        flow.Blocks.Add(new FlowParagraphBlock { PlainText = "Stress test paragraph" });
        await RichDocService.SaveFlowAtomicAsync(docxPath, flow);

        try
        {
            await using var vm = new MainWindowViewModel(new PdfiumRenderEngine(), settingsFilePath: Path.Combine(dir, "settings.json"));
            vm.PromptOnDirtyTabClose = false;
            var win = new MainWindow { DataContext = vm };
            win.Show();

            string[] sources = [pdfPath, mdPath, xlsxPath, docxPath, pngPath];
            for (int i = 0; i < 20; i++)
            {
                string src = sources[i % sources.Length];
                string copy = Path.Combine(dir, $"item_{i}{Path.GetExtension(src)}");
                File.Copy(src, copy, overwrite: true);
                await vm.LoadFileAsync(copy);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.Equal(20, vm.OpenTabs.Count);

            foreach (var tab in vm.OpenTabs.ToList())
            {
                await vm.CloseWorkspaceAsync(tab);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.Empty(vm.OpenTabs);
            Assert.Equal(0, vm.CachedThumbnailCount);
            win.Close();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
