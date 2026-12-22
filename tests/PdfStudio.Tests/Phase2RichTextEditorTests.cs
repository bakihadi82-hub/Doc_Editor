using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PdfStudio.App.Controls.RichText;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.App.Views.Editors;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats;
using PdfStudio.Core.SpellCheck;
using PdfStudio.Editing.PdfSharp;
using PdfStudio.Rendering.Pdfium;
using SkiaSharp;
using Xunit;

namespace PdfStudio.Tests;

public sealed class Phase2RichTextEditorTests
{
    private static byte[] CreateSamplePngBytes(int w = 48, int h = 32)
    {
        using var bmp = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(new SKColor(0x18, 0x5A, 0xBD));
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public async Task FlowDocx_FullRoundTrip_PreservesFormattingListsTablesImagesPageSetupAndHeaders()
    {
        var ct = TestContext.Current.CancellationToken;
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP2Docx_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string path = Path.Combine(tempDir, "RichFull.docx");
        string pdfPath = Path.Combine(tempDir, "RichFull.pdf");

        try
        {
            var doc = FlowDocument.CreateBlank("Georgia");
            doc.Blocks.Clear();
            doc.PageSettings.ApplyPaperSize(PaperSizePreset.A4);
            doc.PageSettings.Orientation = PageOrientation.Landscape;
            doc.PageSettings.ApplyMarginPreset(PageMarginPreset.Narrow);
            doc.PageSettings.HeaderText = "Confidential Header";
            doc.PageSettings.FooterText = "Footer Notice";

            doc.Blocks.Add(new FlowParagraphBlock
            {
                StyleId = FlowStyleIds.Heading1,
                Alignment = FlowTextAlignment.Center,
                KeepWithNext = true,
                Runs = [new FlowRun { Text = "Annual Specification", FontFamily = "Georgia", FontSizePt = 18, IsBold = true, ForegroundHex = "#185ABD" }]
            });
            doc.Blocks.Add(new FlowParagraphBlock
            {
                Alignment = FlowTextAlignment.Justify,
                LineSpacing = 1.5,
                SpaceBeforePt = 6,
                SpaceAfterPt = 10,
                LeftIndentPt = 18,
                FirstLineIndentPt = 12,
                Runs =
                [
                    new FlowRun { Text = "Normal " },
                    new FlowRun { Text = "struck", IsStrikethrough = true, HighlightHex = "#FFF59D", ForegroundHex = "#B72B2B" },
                    new FlowRun { Text = " H" },
                    new FlowRun { Text = "2", IsSubscript = true },
                    new FlowRun { Text = "O E=mc" },
                    new FlowRun { Text = "2", IsSuperscript = true }
                ]
            });
            doc.Blocks.Add(new FlowParagraphBlock { ListKind = FlowListKind.Bullet, ListLevel = 0, Runs = [new FlowRun { Text = "Level 0" }] });
            doc.Blocks.Add(new FlowParagraphBlock { ListKind = FlowListKind.Bullet, ListLevel = 1, Runs = [new FlowRun { Text = "Level 1" }] });
            doc.Blocks.Add(new FlowParagraphBlock { ListKind = FlowListKind.Numbered, ListLevel = 2, Runs = [new FlowRun { Text = "Level 2" }] });
            doc.Blocks.Add(new FlowHorizontalRuleBlock { ColorHex = "#185ABD", ThicknessPt = 1.5 });
            doc.Blocks.Add(new FlowImageBlock { ImageBytes = CreateSamplePngBytes(), MimeType = "image/png", WidthPt = 96, HeightPt = 64, AltText = "Blue box" });
            doc.Blocks.Add(new FlowTableBlock
            {
                Rows =
                [
                    new FlowTableRow { Cells = [new() { Text = "Key", ShadingHex = "#DBEAFE" }, new() { Text = "Val" }] },
                    new FlowTableRow { Cells = [new() { Text = "A" }, new() { Text = "B" }] }
                ]
            });
            doc.Blocks.Add(new FlowPageBreakBlock());
            doc.Blocks.Add(new FlowParagraphBlock { Runs = [new FlowRun { Text = "Second page body" }] });

            await RichDocService.SaveFlowAtomicAsync(path, doc, ct);

            // Verify numbering XML schema order.
            using (var pkg = WordprocessingDocument.Open(path, false))
            {
                var numChildren = pkg.MainDocumentPart!.NumberingDefinitionsPart!.Numbering!.ChildElements.ToList();
                int lastAbs = numChildren.FindLastIndex(x => x is AbstractNum);
                int firstNum = numChildren.FindIndex(x => x is NumberingInstance);
                Assert.True(lastAbs >= 0 && firstNum > lastAbs);
            }

            var reloaded = await RichDocService.LoadFlowAsync(path, ct);
            Assert.Equal(PaperSizePreset.A4, reloaded.PageSettings.PaperSize);
            Assert.Equal(PageOrientation.Landscape, reloaded.PageSettings.Orientation);
            Assert.Equal(PageMarginPreset.Narrow, reloaded.PageSettings.MarginPreset);
            Assert.Equal("Confidential Header", reloaded.PageSettings.HeaderText);
            Assert.Equal("Footer Notice", reloaded.PageSettings.FooterText);

            var h1 = Assert.IsType<FlowParagraphBlock>(reloaded.Blocks[0]);
            Assert.Equal(FlowStyleIds.Heading1, h1.StyleId);
            Assert.Equal(FlowTextAlignment.Center, h1.Alignment);
            Assert.Equal("Georgia", h1.Runs[0].FontFamily);
            Assert.Equal(18, h1.Runs[0].FontSizePt!.Value, 1);
            Assert.Equal("#185ABD", h1.Runs[0].ForegroundHex);

            var p1 = Assert.IsType<FlowParagraphBlock>(reloaded.Blocks[1]);
            Assert.Equal(FlowTextAlignment.Justify, p1.Alignment);
            Assert.Equal(1.5, p1.LineSpacing, 1);
            Assert.Contains(p1.Runs, r => r.IsStrikethrough && r.HighlightHex == "#FFF59D" && r.Text == "struck");
            Assert.Contains(p1.Runs, r => r.IsSubscript && r.Text == "2");
            Assert.Contains(p1.Runs, r => r.IsSuperscript && r.Text == "2");

            Assert.Equal(1, Assert.IsType<FlowParagraphBlock>(reloaded.Blocks[3]).ListLevel);
            Assert.Equal(2, Assert.IsType<FlowParagraphBlock>(reloaded.Blocks[4]).ListLevel);
            Assert.Equal(FlowListKind.Numbered, Assert.IsType<FlowParagraphBlock>(reloaded.Blocks[4]).ListKind);
            Assert.IsType<FlowHorizontalRuleBlock>(reloaded.Blocks[5]);
            var img = Assert.IsType<FlowImageBlock>(reloaded.Blocks[6]);
            Assert.NotEmpty(img.ImageBytes);
            var tbl = Assert.IsType<FlowTableBlock>(reloaded.Blocks[7]);
            Assert.Equal("#DBEAFE", tbl.Rows[0].Cells[0].ShadingHex);
            Assert.IsType<FlowPageBreakBlock>(reloaded.Blocks[8]);
            Assert.Equal("Second page body", Assert.IsType<FlowParagraphBlock>(reloaded.Blocks[9]).PlainText);

            // Export FlowDocument to PDF and verify extracted pages & text via PDFium.
            await PdfFormatExporter.ExportFlowDocumentAsync(reloaded, pdfPath, ct);
            await using var pdf = new PdfiumRenderEngine();
            await pdf.OpenAsync(pdfPath, ct: ct);
            Assert.Equal(2, pdf.PageCount);
            Assert.Contains("Annual Specification", await pdf.ExtractPageTextAsync(0, ct));
            Assert.Contains("Second page body", await pdf.ExtractPageTextAsync(1, ct));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void FlowTransactionHistory_CoalescesTypingWithin500ms_AndBreaksOnWhitespace()
    {
        var history = new FlowTransactionHistory();
        var doc = FlowDocument.CreateBlank();
        var t0 = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);

        history.Record(FlowTransactionKind.InsertText, doc, new(new(0, 0), new(0, 0)), new(0, 1), false, t0);
        ((FlowParagraphBlock)doc.Blocks[0]).PlainText = "H";
        history.Record(FlowTransactionKind.InsertText, doc, new(new(0, 1), new(0, 1)), new(0, 2), false, t0.AddMilliseconds(120));
        ((FlowParagraphBlock)doc.Blocks[0]).PlainText = "Hi";
        Assert.Equal(1, history.UndoCount);

        history.Record(FlowTransactionKind.InsertText, doc, new(new(0, 2), new(0, 2)), new(0, 3), breaksCoalescing: true, t0.AddMilliseconds(200));
        ((FlowParagraphBlock)doc.Blocks[0]).PlainText = "Hi ";
        history.Record(FlowTransactionKind.InsertText, doc, new(new(0, 3), new(0, 3)), new(0, 4), false, t0.AddMilliseconds(260));
        ((FlowParagraphBlock)doc.Blocks[0]).PlainText = "Hi !";
        Assert.Equal(3, history.UndoCount);

        var undo1 = history.Undo(doc, FlowSelection.Zero);
        Assert.NotNull(undo1);
        Assert.Equal("Hi ", ((FlowParagraphBlock)undo1!.Snapshot.Blocks[0]).PlainText);
    }

    [Fact]
    public void FlowClipboardCodec_HtmlAndRtf_RoundTripFormatting()
    {
        var styles = FlowStyleSheet.CreateDefault();
        var blocks = new List<FlowBlock>
        {
            new FlowParagraphBlock
            {
                StyleId = FlowStyleIds.Heading2,
                Alignment = FlowTextAlignment.Center,
                Runs =
                [
                    new FlowRun { Text = "Bold ", IsBold = true, ForegroundHex = "#185ABD" },
                    new FlowRun { Text = "Italic", IsItalic = true, IsUnderline = true }
                ]
            }
        };

        string html = FlowClipboardCodec.SerializeHtmlFragment(blocks, styles);
        Assert.Contains("<!--StartFragment-->", html);
        Assert.True(FlowClipboardCodec.TryParseHtml(html, out var fromHtml));
        var hPara = Assert.IsType<FlowParagraphBlock>(fromHtml[0]);
        Assert.Equal(FlowStyleIds.Heading2, hPara.StyleId);
        Assert.Equal(FlowTextAlignment.Center, hPara.Alignment);
        Assert.Contains(hPara.Runs, r => r.IsBold && r.ForegroundHex == "#185ABD");
        Assert.Contains(hPara.Runs, r => r.IsItalic && r.IsUnderline);

        string rtf = FlowClipboardCodec.SerializeRtf(blocks, styles);
        Assert.StartsWith("{\\rtf1", rtf);
        Assert.True(FlowClipboardCodec.TryParseRtf(rtf, out var fromRtf));
        var rPara = Assert.IsType<FlowParagraphBlock>(fromRtf[0]);
        Assert.Contains(rPara.Runs, r => r.IsBold && r.Text.Contains("Bold"));
        Assert.Contains(rPara.Runs, r => r.IsItalic && r.IsUnderline && r.Text.Contains("Italic"));
    }

    [Fact]
    public async Task SpellCheckService_DetectsTyposSuggestsRegionalVariantsAndPersistsUserDict()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioSpell_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dictPath = Path.Combine(tempDir, "user_dict.txt");

        try
        {
            var svc = new SpellCheckService(dictPath);
            Assert.False(svc.CheckWord("teh"));
            Assert.Contains("the", svc.Suggest("teh", 5), StringComparer.OrdinalIgnoreCase);
            Assert.False(svc.CheckWord("documnt"));
            Assert.Contains("document", svc.Suggest("documnt", 5), StringComparer.OrdinalIgnoreCase);

            // URLs and ALL-CAPS acronyms ignored
            Assert.True(svc.CheckWord("PDF"));
            Assert.True(svc.CheckWord("https://example.com/typozz"));

            // Regional overlay en-GB accepts "colour"
            svc.Language = "en-GB";
            Assert.True(svc.CheckWord("colour"));
            svc.Language = "en-US";

            // AddToDictionary persists atomically across instances
            Assert.False(svc.CheckWord("xqvzbrand"));
            svc.AddToDictionary("xqvzbrand");
            Assert.True(svc.CheckWord("xqvzbrand"));

            var svc2 = new SpellCheckService(dictPath);
            Assert.True(svc2.CheckWord("xqvzbrand"));

            // IgnoreAll works in-session
            Assert.False(svc2.CheckWord("zzqignore"));
            svc2.IgnoreAll("zzqignore");
            Assert.True(svc2.CheckWord("zzqignore"));

            var doc = FlowDocument.CreateBlank();
            ((FlowParagraphBlock)doc.Blocks[0]).PlainText = "See https://example.com/zz and API for teh documnt.";
            var errors = await svc2.CheckDocumentAsync(doc, TestContext.Current.CancellationToken);
            Assert.Equal(2, errors.Count);
            Assert.Contains(errors, e => e.Word == "teh");
            Assert.Contains(errors, e => e.Word == "documnt");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void FlowLayoutEngine_PaginatesBreaksAndComputesMultiParagraphSelection()
    {
        var doc = FlowDocument.CreateBlank();
        doc.Blocks.Clear();
        doc.Blocks.Add(new FlowParagraphBlock { Runs = [new FlowRun { Text = "First paragraph line" }] });
        doc.Blocks.Add(new FlowPageBreakBlock());
        doc.Blocks.Add(new FlowParagraphBlock { Runs = [new FlowRun { Text = "Second page line" }] });

        using var layout = FlowLayoutEngine.BuildLayout(doc, 1000, 100);
        Assert.Equal(2, layout.Pages.Count);
        Assert.Equal(1, FlowLayoutEngine.GetPageNumberForPosition(layout, new FlowPosition(0, 0)));
        Assert.Equal(2, FlowLayoutEngine.GetPageNumberForPosition(layout, new FlowPosition(2, 0)));

        var selRects = FlowLayoutEngine.GetSelectionRects(layout, new FlowSelection(new FlowPosition(0, 0), new FlowPosition(2, 6)));
        Assert.True(selRects.Count >= 2);
        Assert.NotEqual(default, FlowLayoutEngine.GetCaretRect(layout, new FlowPosition(0, 5)));
    }

    [AvaloniaFact]
    public void FlowLayoutEngine_SplitsLongParagraphAcrossPages_WithValidCaretAndSelectionOnBothPages()
    {
        var doc = FlowDocument.CreateBlank();
        doc.Blocks.Clear();
        string longText = string.Join(" ", Enumerable.Repeat(
            "This is a flowing paragraph sentence designed to span multiple physical paper pages cleanly with widow and orphan protection.",
            45));
        doc.Blocks.Add(new FlowParagraphBlock { LineSpacing = 1.5, Runs = [new FlowRun { Text = longText, FontSizePt = 14 }] });

        using var layout = FlowLayoutEngine.BuildLayout(doc, 1000, 100);
        Assert.True(layout.Pages.Count >= 2, $"Expected >=2 pages for long paragraph, got {layout.Pages.Count}");
        Assert.True(layout.AllBlocks.Count >= 2, "Expected sliced LaidOutBlock entries across pages");
        Assert.Equal(1, FlowLayoutEngine.GetPageNumberForPosition(layout, new FlowPosition(0, 0)));
        Assert.True(FlowLayoutEngine.GetPageNumberForPosition(layout, new FlowPosition(0, longText.Length - 1)) >= 2);

        var startCaret = FlowLayoutEngine.GetCaretRect(layout, new FlowPosition(0, 0));
        var endCaret = FlowLayoutEngine.GetCaretRect(layout, new FlowPosition(0, longText.Length - 1));
        Assert.NotEqual(default, startCaret);
        Assert.NotEqual(default, endCaret);
        Assert.True(endCaret.Top > layout.Pages[1].SheetRect.Top);

        var spanRects = FlowLayoutEngine.GetSelectionRects(layout, new FlowSelection(new FlowPosition(0, 10), new FlowPosition(0, longText.Length - 10)));
        Assert.Contains(spanRects, r => r.Top < layout.Pages[0].SheetRect.Bottom);
        Assert.Contains(spanRects, r => r.Top > layout.Pages[1].SheetRect.Top);
    }

    [AvaloniaFact]
    public async Task RichDocEditorView_MountsPaginatedCanvasAndRulers_WithZeroStackedBlockTextBoxes()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP2Ui_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm };
            window.Show();

            await vm.NewRichDocFromTemplateCommand.ExecuteAsync("report");
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var editor = window.GetVisualDescendants().OfType<RichDocEditorView>().FirstOrDefault();
            Assert.NotNull(editor);
            Assert.NotNull(editor!.FindControl<RichDocumentCanvasControl>("DocCanvas"));
            Assert.Equal(2, editor.GetVisualDescendants().OfType<PageRulerControl>().Count());

            // Ensure no stacked block <TextBox> controls remain inside the document canvas/desk.
            var scroll = editor.FindControl<ScrollViewer>("DocumentScrollViewer");
            Assert.NotNull(scroll);
            Assert.Empty(scroll!.GetVisualDescendants().OfType<TextBox>());

            // Exercise ruler toggle, style, margin preset, word count & spelling dialogs
            var rich = Assert.IsType<RichDocWorkspaceViewModel>(vm.ActiveTab);
            Assert.True(rich.ShowRulers);
            rich.ToggleRulersCommand.Execute(null);
            Assert.False(rich.ShowRulers);
            rich.SetMarginPresetCommand.Execute("Narrow");
            Assert.True(rich.IsNarrowMargins);
            rich.SetPageOrientationCommand.Execute("Landscape");
            Assert.True(rich.IsLandscape);
            rich.OpenWordCountDialogCommand.Execute(null);
            Assert.True(vm.IsRichDocWordCountDialogOpen);
            vm.HandleEscapeCommand.Execute(null);
            Assert.False(vm.IsRichDocWordCountDialogOpen);

            rich.OpenSpellingDialogCommand.Execute(null);
            Assert.True(vm.IsRichDocSpellingDialogOpen);
            vm.HandleEscapeCommand.Execute(null);
            Assert.False(vm.IsRichDocSpellingDialogOpen);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
