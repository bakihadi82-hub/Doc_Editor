using System.IO.Compression;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using PdfStudio.App.Services;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.App.Views.Editors;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Formats.Epub;
using PdfStudio.Core.Formats.Html;
using PdfStudio.Core.Formats.Odf;
using PdfStudio.Core.Formats.Pptx;
using PdfStudio.Core.Formats.Rtf;
using PdfStudio.Editing.PdfSharp;
using PdfStudio.Rendering.Pdfium;
using SkiaSharp;
using Xunit;
using A = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace PdfStudio.Tests;

public sealed class Phase3MultiFormatTests
{
    private static string CreateTempDir(string prefix)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"PdfStudioP3_{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static byte[] CreateSamplePngBytes(int w = 32, int h = 24, SKColor? color = null)
    {
        using var bmp = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp)) canvas.Clear(color ?? new SKColor(0x18, 0x5A, 0xBD));
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] CreateSyntheticAnimatedGifBytes()
    {
        // Minimal valid 1x1 2-frame GIF89a with graphic control extensions (blue frame + red frame).
        return
        [
            0x47, 0x49, 0x46, 0x38, 0x39, 0x61, // GIF89a
            0x01, 0x00, 0x01, 0x00,             // 1x1 logical screen
            0x80, 0x00, 0x00,                   // GCT flag, 2 colors
            0x00, 0x00, 0xFF,                   // Color 0: Blue
            0xFF, 0x00, 0x00,                   // Color 1: Red
            0x21, 0xF9, 0x04, 0x04, 0x0A, 0x00, 0x00, 0x00, // GCE frame 1 (100ms)
            0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
            0x02, 0x02, 0x44, 0x01, 0x00,       // LZW pixel 0
            0x21, 0xF9, 0x04, 0x04, 0x0A, 0x00, 0x00, 0x00, // GCE frame 2 (100ms)
            0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
            0x02, 0x02, 0x4C, 0x01, 0x00,       // LZW pixel 1
            0x3B                                // Trailer
        ];
    }

    private static string CreateSyntheticPptx(string path)
    {
        using var presDoc = PresentationDocument.Create(path, PresentationDocumentType.Presentation);
        var presPart = presDoc.AddPresentationPart();
        presPart.Presentation = new P.Presentation
        {
            SlideSize = new P.SlideSize { Cx = 9144000, Cy = 5143500 }, // 16:9 960x540px
            SlideIdList = new P.SlideIdList()
        };

        uint slideIdVal = 256;
        for (int i = 1; i <= 2; i++)
        {
            var slidePart = presPart.AddNewPart<SlidePart>();
            var titleShape = new P.Shape(
                new P.NonVisualShapeProperties(
                    new P.NonVisualDrawingProperties { Id = 2U, Name = "Title" },
                    new P.NonVisualShapeDrawingProperties(),
                    new P.ApplicationNonVisualDrawingProperties(new P.PlaceholderShape { Type = P.PlaceholderValues.Title })),
                new P.ShapeProperties(
                    new A.Transform2D(new A.Offset { X = 457200, Y = 457200 }, new A.Extents { Cx = 8229600, Cy = 914400 })),
                new P.TextBody(
                    new A.BodyProperties(),
                    new A.ListStyle(),
                    new A.Paragraph(new A.Run(
                        new A.RunProperties { FontSize = 2800, Bold = true },
                        new A.Text($"Quarterly Review Slide {i}")))));

            var tableFrame = new P.GraphicFrame(
                new P.NonVisualGraphicFrameProperties(
                    new P.NonVisualDrawingProperties { Id = 3U, Name = "Table" },
                    new P.NonVisualGraphicFrameDrawingProperties(),
                    new P.ApplicationNonVisualDrawingProperties()),
                new P.Transform(new A.Offset { X = 457200, Y = 1828800 }, new A.Extents { Cx = 6000000, Cy = 1500000 }),
                new A.Graphic(new A.GraphicData(
                    new A.Table(
                        new A.TableRow(
                            new A.TableCell(new A.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(new A.Text("Metric"))))),
                            new A.TableCell(new A.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(new A.Text("Value")))))),
                        new A.TableRow(
                            new A.TableCell(new A.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(new A.Text("Growth"))))),
                            new A.TableCell(new A.TextBody(new A.BodyProperties(), new A.ListStyle(), new A.Paragraph(new A.Run(new A.Text($"1{i}%")))))))
                )
                { Uri = "http://schemas.openxmlformats.org/drawingml/2006/table" }));

            slidePart.Slide = new P.Slide(
                new P.CommonSlideData(
                    new P.Background(new P.BackgroundProperties(new A.SolidFill(new A.RgbColorModelHex { Val = "F8FAFC" }))),
                    new P.ShapeTree(
                        new P.NonVisualGroupShapeProperties(
                            new P.NonVisualDrawingProperties { Id = 1U, Name = "" },
                            new P.NonVisualGroupShapeDrawingProperties(),
                            new P.ApplicationNonVisualDrawingProperties()),
                        new P.GroupShapeProperties(new A.TransformGroup()),
                        titleShape,
                        tableFrame)));

            var notesPart = slidePart.AddNewPart<NotesSlidePart>();
            notesPart.NotesSlide = new P.NotesSlide(
                new P.CommonSlideData(
                    new P.ShapeTree(
                        new P.NonVisualGroupShapeProperties(
                            new P.NonVisualDrawingProperties { Id = 1U, Name = "" },
                            new P.NonVisualGroupShapeDrawingProperties(),
                            new P.ApplicationNonVisualDrawingProperties()),
                        new P.GroupShapeProperties(new A.TransformGroup()),
                        new P.Shape(
                            new P.NonVisualShapeProperties(
                                new P.NonVisualDrawingProperties { Id = 2U, Name = "Notes" },
                                new P.NonVisualShapeDrawingProperties(),
                                new P.ApplicationNonVisualDrawingProperties()),
                            new P.ShapeProperties(),
                            new P.TextBody(
                                new A.BodyProperties(),
                                new A.ListStyle(),
                                new A.Paragraph(new A.Run(new A.Text($"Presenter notes for slide {i}"))))))));

            presPart.Presentation.SlideIdList.AppendChild(new P.SlideId
            {
                Id = slideIdVal++,
                RelationshipId = presPart.GetIdOfPart(slidePart)
            });
        }

        presPart.Presentation.Save();
        return path;
    }

    private static string CreateSyntheticEpub(string path)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

        var mime = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
        using (var s = mime.Open()) s.Write(Encoding.ASCII.GetBytes("application/epub+zip"));

        void AddText(string name, string content)
        {
            var e = zip.CreateEntry(name);
            using var s = e.Open();
            var b = Encoding.UTF8.GetBytes(content);
            s.Write(b, 0, b.Length);
        }

        AddText("META-INF/container.xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles><rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/></rootfiles>
            </container>
            """);

        AddText("OEBPS/content.opf", """
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:title>Sample E-Book</dc:title></metadata>
              <manifest>
                <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
                <item id="ch1" href="ch1.xhtml" media-type="application/xhtml+xml"/>
                <item id="ch2" href="ch2.xhtml" media-type="application/xhtml+xml"/>
              </manifest>
              <spine><itemref idref="ch1"/><itemref idref="ch2"/></spine>
            </package>
            """);

        AddText("OEBPS/nav.xhtml", """
            <html xmlns="http://www.w3.org/1999/xhtml"><body><nav><ol>
              <li><a href="ch1.xhtml">Chapter One</a></li>
              <li><a href="ch2.xhtml">Chapter Two</a></li>
            </ol></nav></body></html>
            """);

        AddText("OEBPS/ch1.xhtml", "<html><body><h1>Chapter One</h1><p>Opening paragraph of the book.</p></body></html>");
        AddText("OEBPS/ch2.xhtml", "<html><body><p>Second chapter body relying on NAV title.</p></body></html>");
        return path;
    }

    [Fact]
    public async Task Odt_FullRoundTrip_UncompressedMimetypeFirst_AndExportPdf()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Odt");
        string odtPath = Path.Combine(dir, "sample.odt");
        string pdfPath = Path.Combine(dir, "sample.pdf");
        byte[] png = CreateSamplePngBytes();

        try
        {
            var doc = FlowDocument.CreateBlank();
            doc.Blocks.Clear();
            doc.Blocks.Add(new FlowParagraphBlock { StyleId = FlowStyleIds.Heading1, Runs = [new FlowRun { Text = "ODT Heading" }] });
            doc.Blocks.Add(new FlowParagraphBlock
            {
                Runs =
                [
                    new FlowRun { Text = "Plain " },
                    new FlowRun { Text = "BoldColor", IsBold = true, IsItalic = true, ForegroundHex = "#185ABD" }
                ]
            });
            doc.Blocks.Add(new FlowParagraphBlock { ListKind = FlowListKind.Bullet, Runs = [new FlowRun { Text = "Bullet item" }] });
            doc.Blocks.Add(new FlowParagraphBlock { ListKind = FlowListKind.Numbered, Runs = [new FlowRun { Text = "Numbered item" }] });
            doc.Blocks.Add(new FlowTableBlock
            {
                ColumnWidthsPt = [140, 140],
                Rows =
                [
                    new FlowTableRow { Cells = [new FlowTableCell { Text = "H1", ShadingHex = "#DBEAFE" }, new FlowTableCell { Text = "H2" }] },
                    new FlowTableRow { Cells = [new FlowTableCell { Text = "A" }, new FlowTableCell { Text = "B" }] }
                ]
            });
            doc.Blocks.Add(new FlowImageBlock { ImageBytes = png, MimeType = "image/png", WidthPt = 64, HeightPt = 48 });

            await OdtDocumentService.SaveAtomicAsync(odtPath, doc, ct);

            // Assert ODF spec: first entry is 'mimetype' uncompressed.
            using (var zip = ZipFile.OpenRead(odtPath))
            {
                Assert.True(zip.Entries.Count > 0);
                var first = zip.Entries[0];
                Assert.Equal("mimetype", first.FullName);
                Assert.Equal(first.Length, first.CompressedLength);
                using var sr = new StreamReader(first.Open(), Encoding.ASCII);
                Assert.Equal(OdtDocumentService.OdtMimeType, sr.ReadToEnd());
            }

            var loaded = await OdtDocumentService.LoadAsync(odtPath, ct);
            Assert.Contains(loaded.Blocks.OfType<FlowParagraphBlock>(), p => p.StyleId == FlowStyleIds.Heading1 && p.PlainText == "ODT Heading");
            var richP = loaded.Blocks.OfType<FlowParagraphBlock>().First(p => p.PlainText.Contains("BoldColor"));
            var boldRun = richP.Runs.First(r => r.Text.Contains("BoldColor"));
            Assert.True(boldRun.IsBold);
            Assert.True(boldRun.IsItalic);
            Assert.Equal("#185ABD", boldRun.ForegroundHex);
            Assert.Contains(loaded.Blocks.OfType<FlowParagraphBlock>(), p => p.ListKind == FlowListKind.Bullet && p.PlainText == "Bullet item");
            Assert.Contains(loaded.Blocks.OfType<FlowParagraphBlock>(), p => p.ListKind == FlowListKind.Numbered && p.PlainText == "Numbered item");
            var tbl = loaded.Blocks.OfType<FlowTableBlock>().Single();
            Assert.Equal("#DBEAFE", tbl.Rows[0].Cells[0].ShadingHex);
            var img = loaded.Blocks.OfType<FlowImageBlock>().Single();
            Assert.Equal(png, img.ImageBytes);

            var pdfRes = await DocumentExportService.Default.ExportFlowDocumentAsync(loaded, ExportFormat.Pdf, pdfPath, ct);
            Assert.True(pdfRes.Succeeded);
            Assert.True(new FileInfo(pdfPath).Length > 0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Rtf_RoundTrip_FormattingUnicodeTable_AndExportPdf()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Rtf");
        string rtfPath = Path.Combine(dir, "sample.rtf");
        string pdfPath = Path.Combine(dir, "sample.pdf");

        try
        {
            var doc = FlowDocument.CreateBlank();
            doc.Blocks.Clear();
            doc.Blocks.Add(new FlowParagraphBlock
            {
                Runs =
                [
                    new FlowRun { Text = "Café — Résumé " },
                    new FlowRun { Text = "Styled", IsBold = true, IsItalic = true, IsUnderline = true, ForegroundHex = "#B72B2B" }
                ]
            });
            doc.Blocks.Add(new FlowParagraphBlock { ListKind = FlowListKind.Bullet, Runs = [new FlowRun { Text = "Item One" }] });
            doc.Blocks.Add(new FlowTableBlock
            {
                Rows =
                [
                    new FlowTableRow { Cells = [new FlowTableCell { Text = "Col1" }, new FlowTableCell { Text = "Col2" }] },
                    new FlowTableRow { Cells = [new FlowTableCell { Text = "V1" }, new FlowTableCell { Text = "V2" }] }
                ]
            });

            await RtfDocumentService.SaveAtomicAsync(rtfPath, doc, ct);
            var loaded = await RtfDocumentService.LoadAsync(rtfPath, ct);

            var para = loaded.Blocks.OfType<FlowParagraphBlock>().First(p => p.PlainText.Contains("Styled"));
            Assert.Contains("Café — Résumé", para.PlainText);
            var styledRun = para.Runs.First(r => r.Text.Contains("Styled"));
            Assert.True(styledRun.IsBold);
            Assert.True(styledRun.IsItalic);
            Assert.True(styledRun.IsUnderline);
            Assert.Equal("#B72B2B", styledRun.ForegroundHex);
            Assert.Contains(loaded.Blocks.OfType<FlowParagraphBlock>(), p => p.PlainText.Contains("Item One"));
            var tbl = loaded.Blocks.OfType<FlowTableBlock>().Single();
            Assert.Equal("Col1", tbl.Rows[0].Cells[0].Text);
            Assert.Equal("V2", tbl.Rows[1].Cells[1].Text);

            var pdfRes = await DocumentExportService.Default.ExportFlowDocumentAsync(loaded, ExportFormat.Pdf, pdfPath, ct);
            Assert.True(pdfRes.Succeeded);
            Assert.True(new FileInfo(pdfPath).Length > 0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Ods_RoundTrip_MultiSheetFormulaStyles_AndExportPdf()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Ods");
        string odsPath = Path.Combine(dir, "book.ods");
        string pdfPath = Path.Combine(dir, "book.pdf");

        try
        {
            var wb = new SpreadsheetWorkbookData();
            var s1 = new SpreadsheetSheetData { Name = "Sales" };
            s1.Rows.Add(["Item", "Amount"]);
            s1.CellMetadata.Add([new SpreadsheetCellMetadata { IsBold = true, FillHex = "#DBEAFE", LoadedDisplayValue = "Item" }, null]);
            s1.Rows.Add(["Alpha", "10"]);
            s1.CellMetadata.Add([null, new SpreadsheetCellMetadata { OriginalRawValue = "10" }]);
            s1.Rows.Add(["Beta", "25"]);
            s1.CellMetadata.Add([null, new SpreadsheetCellMetadata { OriginalRawValue = "25" }]);
            s1.Rows.Add(["Total", "35"]);
            s1.CellMetadata.Add([null, new SpreadsheetCellMetadata { FormulaText = "SUM(B2:B3)", OriginalRawValue = "35" }]);
            wb.Sheets.Add(s1);

            var s2 = new SpreadsheetSheetData { Name = "Notes" };
            s2.Rows.Add(["Summary"]);
            s2.CellMetadata.Add([null]);
            wb.Sheets.Add(s2);

            await OdsSpreadsheetService.SaveAtomicAsync(odsPath, wb, ct);

            using (var zip = ZipFile.OpenRead(odsPath))
            {
                var first = zip.Entries[0];
                Assert.Equal("mimetype", first.FullName);
                Assert.Equal(first.Length, first.CompressedLength);
                using var sr = new StreamReader(first.Open(), Encoding.ASCII);
                Assert.Equal(OdsSpreadsheetService.OdsMimeType, sr.ReadToEnd());
            }

            var loaded = await OdsSpreadsheetService.LoadAsync(odsPath, ct);
            Assert.Equal(2, loaded.Sheets.Count);
            Assert.Equal("Sales", loaded.Sheets[0].Name);
            Assert.Equal(true, loaded.Sheets[0].GetCellMetadata(0, 0)?.IsBold);
            Assert.Equal("#DBEAFE", loaded.Sheets[0].GetCellMetadata(0, 0)?.FillHex);
            Assert.Equal("SUM(B2:B3)", loaded.Sheets[0].GetCellMetadata(3, 1)?.FormulaText);
            Assert.Equal("35", loaded.Sheets[0].Rows[3][1]);

            var pdfRes = await DocumentExportService.Default.ExportSpreadsheetAsync(loaded, ExportFormat.Pdf, pdfPath, ct: ct);
            Assert.True(pdfRes.Succeeded);
            Assert.True(new FileInfo(pdfPath).Length > 0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void FormulaEngine_EvaluatesPrecedenceFunctionsCrossSheetAndErrors()
    {
        var wb = new SpreadsheetWorkbookData();
        var s1 = new SpreadsheetSheetData { Name = "Sheet1" };
        s1.Rows.Add(["Key", "Val"]);
        s1.Rows.Add(["A", "10"]);
        s1.Rows.Add(["B", "20"]);
        s1.Rows.Add(["C", "30"]);
        s1.Rows.Add(["Cycle1", "0"]);
        s1.Rows.Add(["Cycle2", "0"]);
        s1.SetCellMetadata(4, 1, new SpreadsheetCellMetadata { FormulaText = "B6+1" });
        s1.SetCellMetadata(5, 1, new SpreadsheetCellMetadata { FormulaText = "B5+1" });
        wb.Sheets.Add(s1);

        var s2 = new SpreadsheetSheetData { Name = "Sheet2" };
        s2.Rows.Add(["5"]);
        wb.Sheets.Add(s2);

        Assert.Equal("14", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "2+3*4"));
        Assert.Equal("20", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "(2+3)*4"));
        Assert.Equal("8", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "2^3"));
        Assert.Equal("60", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "SUM(B2:B4)"));
        Assert.Equal("20", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "AVERAGE(B2:B4)"));
        Assert.Equal("3", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "COUNT(B2:B4)"));
        Assert.Equal("10", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "MIN(B2:B4)"));
        Assert.Equal("30", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "MAX(B2:B4)"));
        Assert.Equal("High", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "IF(B4>25,\"High\",\"Low\")"));
        Assert.Equal("3.14", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "ROUND(3.14159,2)"));
        Assert.Equal("AB", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "CONCAT(A2,A3)"));
        Assert.Equal("5", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "LEN(\"Hello\")"));
        Assert.Equal("20", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "VLOOKUP(\"B\",A2:B4,2,FALSE)"));
        Assert.Equal("65", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "SUM(B2:B4)+Sheet2!A1"));
        Assert.Equal("#DIV/0!", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "10/0"));
        Assert.Equal("#CYCLE!", SpreadsheetFormulaEngine.EvaluateFormula(wb, 0, "B5", new HashSet<(int, int, int)> { (0, 4, 1) }));
    }

    [Fact]
    public async Task Spreadsheet_FormulaBarStylingFreezeTsvAndCsvAutoDetection()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Sheet");
        string xlsxPath = Path.Combine(dir, "styled.xlsx");
        string csvSemiPath = Path.Combine(dir, "semi.csv");
        string csvBomPath = Path.Combine(dir, "bom.csv");

        try
        {
            var vm = new SpreadsheetWorkspaceViewModel(xlsxPath);
            var wb = new SpreadsheetWorkbookData();
            var sheet = new SpreadsheetSheetData { Name = "Budget" };
            sheet.Rows.Add(["Item", "Cost"]);
            sheet.Rows.Add(["Rent", "1000"]);
            sheet.Rows.Add(["Util", "200"]);
            sheet.Rows.Add(["Total", ""]);
            wb.Sheets.Add(sheet);
            vm.LoadFromWorkbook(wb);

            vm.NotifyCellSelected(3, 1);
            vm.FormulaBarText = "=SUM(B2:B3)";
            vm.CommitFormulaBar();
            Assert.Equal("1200", vm.ActiveSheet!.Rows[3][1]);
            Assert.Equal("=SUM(B2:B3)", vm.FormulaBarText);

            // Editing dependent input recalculates formula live.
            vm.ApplyCellInput(1, 1, "1500");
            Assert.Equal("1700", vm.ActiveSheet.Rows[3][1]);

            // Multi-cell TSV paste.
            vm.NotifyCellSelected(1, 0);
            vm.PasteTsvAtActiveCell("Office\t1400\nInternet\t100");
            Assert.Equal("Office", vm.ActiveSheet.Rows[1][0]);
            Assert.Equal("1500", vm.ActiveSheet.Rows[3][1]);

            // Styling + currency + FreezeTopRow XLSX round-trip.
            vm.NotifyCellSelected(0, 0);
            vm.ToggleCellBoldCommand.Execute(null);
            vm.SetCellFillColorCommand.Execute("#DBEAFE");
            vm.ToggleFreezeTopRowCommand.Execute(null);
            await vm.SaveAsync(xlsxPath, ct);

            var reloaded = await SpreadsheetService.LoadAsync(xlsxPath, ct);
            Assert.True(reloaded.Sheets[0].FreezeTopRow);
            Assert.Equal(true, reloaded.Sheets[0].GetCellMetadata(0, 0)?.IsBold);
            Assert.Equal("#DBEAFE", reloaded.Sheets[0].GetCellMetadata(0, 0)?.FillHex);

            // Semicolon + Windows-1252 CSV detection.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            File.WriteAllBytes(csvSemiPath, Encoding.GetEncoding(1252).GetBytes("Name;Price\r\nCafé;12.5\r\nTea;4.0\r\n"));
            var semiWb = await SpreadsheetService.LoadAsync(csvSemiPath, ct);
            Assert.Equal(';', semiWb.DetectedDelimiter);
            Assert.Equal("Café", semiWb.Sheets[0].Rows[1][0]);
            Assert.Equal("12.5", semiWb.Sheets[0].Rows[1][1]);

            // UTF-8 BOM CSV detection.
            File.WriteAllBytes(csvBomPath, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("A,B\n1,2\n")]);
            var bomWb = await SpreadsheetService.LoadAsync(csvBomPath, ct);
            Assert.Equal("UTF-8 BOM", bomWb.DetectedEncodingName);
            Assert.Equal(',', bomWb.DetectedDelimiter);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public async Task Pptx_LoadsRendersNavigatesExportsPdfAndPng()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Pptx");
        string pptxPath = CreateSyntheticPptx(Path.Combine(dir, "deck.pptx"));
        string pdfPath = Path.Combine(dir, "deck.pdf");
        string pngPath = Path.Combine(dir, "slide1.png");

        try
        {
            var deck = await PptxPresentationService.LoadAsync(pptxPath, ct);
            Assert.Equal(2, deck.Slides.Count);
            Assert.Contains("Slide 1", deck.Slides[0].Title);
            Assert.Contains("Presenter notes for slide 1", deck.Slides[0].SpeakerNotes);

            using (var rendered = PptxSlideRenderer.RenderSlide(deck, deck.Slides[0], 480, 270))
            {
                Assert.Equal(480, rendered.Width);
                Assert.Equal(270, rendered.Height);
            }

            await using var vm = new PresentationWorkspaceViewModel(pptxPath);
            await vm.LoadAsync(ct);
            Assert.Equal(2, vm.SlideCount);
            Assert.Equal(2, vm.NavigationOutline.Count);
            vm.NextSlideCommand.Execute(null);
            Assert.Equal(2, vm.CurrentSlideNumber);

            var search = await vm.FindAsync(new SearchQuery("Presenter notes for slide 1"), ct);
            Assert.Equal(1, search.TotalMatches);
            Assert.Equal(1, vm.CurrentSlideNumber);

            Assert.True((await vm.ExportAsync(ExportFormat.Pdf, pdfPath, ct)).Succeeded);
            Assert.True((await vm.ExportAsync(ExportFormat.Png, pngPath, ct)).Succeeded);
            await using var engine = new PdfiumRenderEngine();
            var pages = await engine.OpenAsync(pdfPath, ct: ct);
            Assert.Equal(2, pages.Count);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Epub_LoadsChaptersOutlineEnforcesReadOnlyAndExportsPdf()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Epub");
        string epubPath = CreateSyntheticEpub(Path.Combine(dir, "book.epub"));
        string pdfPath = Path.Combine(dir, "book.pdf");

        try
        {
            await using var vm = new RichDocWorkspaceViewModel(epubPath);
            await vm.LoadAsync(ct);
            Assert.True(vm.IsReadOnly);
            Assert.True(vm.NavigationOutline.Count >= 2);
            Assert.Contains(vm.NavigationOutline, n => n.Title.Contains("Chapter One"));
            Assert.Contains(vm.NavigationOutline, n => n.Title.Contains("Chapter Two"));

            string before = vm.Document.Blocks.OfType<FlowParagraphBlock>().First().PlainText;
            vm.InsertTextAtCaret("SHOULD_NOT_EDIT");
            string after = vm.Document.Blocks.OfType<FlowParagraphBlock>().First().PlainText;
            Assert.Equal(before, after);

            Assert.True((await vm.ExportAsync(ExportFormat.Pdf, pdfPath, ct)).Succeeded);
            Assert.True(new FileInfo(pdfPath).Length > 0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Images_SvgGifAndMultiPageTiff_DecodeStepAndExportMultiPagePdf()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Img");
        string svgPath = Path.Combine(dir, "icon.svg");
        string gifPath = Path.Combine(dir, "anim.gif");
        string tiffPath = Path.Combine(dir, "multi.tiff");
        string pdfPath = Path.Combine(dir, "multi.pdf");

        try
        {
            File.WriteAllText(svgPath, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120\" height=\"80\"><rect width=\"120\" height=\"80\" fill=\"#185ABD\"/></svg>");
            using (var svgDoc = await ImageDocumentService.LoadDocumentAsync(svgPath, ct))
            {
                Assert.True(svgDoc.IsVectorSvg);
                Assert.Single(svgDoc.Frames);
                Assert.True(svgDoc.Frames[0].Width >= 120);
            }

            File.WriteAllBytes(gifPath, CreateSyntheticAnimatedGifBytes());
            using (var gifDoc = await ImageDocumentService.LoadDocumentAsync(gifPath, ct))
            {
                Assert.True(gifDoc.IsAnimatedGif);
                Assert.Equal(2, gifDoc.Frames.Count);
            }

            using var p1 = new SKBitmap(24, 24, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var p2 = new SKBitmap(24, 24, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            p1.Erase(SKColors.Blue);
            p2.Erase(SKColors.Green);
            File.WriteAllBytes(tiffPath, TiffImageCodec.EncodeMultiPageRgba([p1, p2]));

            await using var vm = new ImageWorkspaceViewModel(tiffPath);
            await vm.LoadAsync(ct);
            Assert.True(vm.IsMultiPageTiff);
            Assert.Equal(2, vm.FrameCount);
            vm.NextFrameCommand.Execute(null);
            Assert.Equal(1, vm.CurrentFrameIndex);

            Assert.True((await vm.ExportAsync(ExportFormat.Pdf, pdfPath, ct)).Succeeded);
            await using var engine = new PdfiumRenderEngine();
            var pages = await engine.OpenAsync(pdfPath, ct: ct);
            Assert.Equal(2, pages.Count);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task HtmlJsonXmlEncodingAndLargeFileGuard_WorkAsExpected()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Code");
        string jsonPath = Path.Combine(dir, "cfg.json");
        string xmlPath = Path.Combine(dir, "data.xml");
        string htmlPath = Path.Combine(dir, "page.html");
        string bigPath = Path.Combine(dir, "huge.log");

        try
        {
            var flow = HtmlToFlowConverter.Convert("<html><head><style>body{color:red}</style></head><body><h1>Hello</h1><script>alert(1)</script><p><b>Bold</b> text</p><ul><li>One</li></ul></body></html>");
            Assert.DoesNotContain(flow.Blocks, b => b.GetPlainText().Contains("alert"));
            Assert.Contains(flow.Blocks.OfType<FlowParagraphBlock>(), p => p.StyleId == FlowStyleIds.Heading1 && p.PlainText == "Hello");

            var htmlVm = new MarkdownTextWorkspaceViewModel(htmlPath);
            Assert.True(htmlVm.SupportsSplitPreview);

            File.WriteAllText(jsonPath, "{\"a\":1,\"b\":[2,3]}");
            var jsonVm = new MarkdownTextWorkspaceViewModel(jsonPath);
            await jsonVm.LoadAsync(ct);
            jsonVm.FormatStructuredCodeCommand.Execute(null);
            Assert.Contains("\n", jsonVm.TextContent);
            Assert.Contains("Valid JSON", jsonVm.CodeValidationStatus);
            jsonVm.SetEncodingCommand.Execute("UTF-8 BOM");
            jsonVm.SetLineEndingCommand.Execute("CRLF");
            await jsonVm.SaveAsync(jsonPath, ct);
            byte[] savedJson = File.ReadAllBytes(jsonPath);
            Assert.Equal(0xEF, savedJson[0]);
            Assert.Contains("\r\n", Encoding.UTF8.GetString(savedJson));

            File.WriteAllText(xmlPath, "<root><broken></root>");
            var xmlVm = new MarkdownTextWorkspaceViewModel(xmlPath);
            await xmlVm.LoadAsync(ct);
            xmlVm.FormatStructuredCodeCommand.Execute(null);
            Assert.Contains("Invalid XML", xmlVm.CodeValidationStatus);

            // > 20 MB sparse/filled large file guard.
            using (var fs = new FileStream(bigPath, FileMode.Create, FileAccess.Write))
            {
                fs.SetLength(MarkdownTextService.MaxEditableBytes + 1024);
                fs.Write(Encoding.ASCII.GetBytes("HEADER LINE\n"));
            }
            var bigVm = new MarkdownTextWorkspaceViewModel(bigPath);
            await bigVm.LoadAsync(ct);
            Assert.True(bigVm.IsLargeFileReadOnly);
            Assert.True(bigVm.IsReadOnly);
            Assert.True(bigVm.HasLargeFileWarning);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task LegacyOle2_DocAndXls_ShowFriendlyBannerAndReadablePreview()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Legacy");
        string docPath = Path.Combine(dir, "legacy.doc");
        string xlsPath = Path.Combine(dir, "legacy.xls");

        try
        {
            byte[] oleHeader = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0x00, 0x00, 0x00, 0x00];
            File.WriteAllBytes(docPath, [.. oleHeader, .. Encoding.Unicode.GetBytes("Legacy Contract Agreement Text")]);
            File.WriteAllBytes(xlsPath, [.. oleHeader, .. Encoding.Unicode.GetBytes("RevenueForecast2026")]);

            Assert.True(LegacyOle2Detector.HasOle2Header(docPath));
            var doc = await RichDocService.LoadFlowAsync(docPath, ct);
            Assert.True(doc.HasUnsupportedElements);
            Assert.Contains("Legacy binary Word", doc.UnsupportedElementsWarning);
            Assert.Contains(doc.Blocks, b => b.GetPlainText().Contains("Legacy Contract Agreement Text"));

            var xls = await SpreadsheetService.LoadAsync(xlsPath, ct);
            Assert.Contains("Legacy binary Excel", xls.LegacyBannerMessage);
            Assert.Contains(xls.Sheets[0].Rows, r => r[0].Contains("RevenueForecast2026"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public async Task ExportMatrix_FormatRegistry_AndHeadlessShellViews()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Matrix");
        string mdPath = Path.Combine(dir, "note.md");
        string docxPath = Path.Combine(dir, "note.docx");
        string odtPath = Path.Combine(dir, "note.odt");
        string rtfPath = Path.Combine(dir, "note.rtf");
        string htmlPath = Path.Combine(dir, "note.html");
        string pdfPath = Path.Combine(dir, "note.pdf");
        string pptxPath = CreateSyntheticPptx(Path.Combine(dir, "deck.pptx"));
        string xlsxPath = Path.Combine(dir, "data.xlsx");

        try
        {
            var reg = DocumentFormatRegistration.CreateDefaultRegistry();
            foreach (string ext in new[] { ".odt", ".rtf", ".epub", ".doc", ".ods", ".xls", ".pptx", ".html", ".htm", ".yaml", ".yml", ".toml", ".ini", ".cs", ".js", ".ts", ".py", ".css", ".sql", ".gif", ".tiff", ".tif", ".svg" })
            {
                Assert.True(reg.IsSupportedFile($"file{ext}"), $"Missing extension: {ext}");
            }

            string md = "# Title\n\nSome **bold** text.";
            File.WriteAllText(mdPath, md);
            Assert.True((await DocumentExportService.Default.ExportMarkdownOrHtmlAsync(md, false, ExportFormat.Docx, docxPath, ct: ct)).Succeeded);
            var fromDocx = await RichDocService.LoadFlowAsync(docxPath, ct);
            Assert.True((await DocumentExportService.Default.ExportFlowDocumentAsync(fromDocx, ExportFormat.Odt, odtPath, ct)).Succeeded);
            var fromOdt = await RichDocService.LoadFlowAsync(odtPath, ct);
            Assert.True((await DocumentExportService.Default.ExportFlowDocumentAsync(fromOdt, ExportFormat.Rtf, rtfPath, ct)).Succeeded);
            Assert.True((await DocumentExportService.Default.ExportFlowDocumentAsync(fromOdt, ExportFormat.Html, htmlPath, ct)).Succeeded);
            Assert.True((await DocumentExportService.Default.ExportFlowDocumentAsync(fromOdt, ExportFormat.Pdf, pdfPath, ct)).Succeeded);
            Assert.True(new FileInfo(pdfPath).Length > 0);

            var wb = new SpreadsheetWorkbookData();
            var sh = new SpreadsheetSheetData { Name = "S1" };
            sh.Rows.Add(["A", "B"]);
            sh.Rows.Add(["1", "2"]);
            wb.Sheets.Add(sh);
            await SpreadsheetService.SaveAtomicAsync(null, xlsxPath, wb, ct);

            await using var vm = new MainWindowViewModel(new PdfiumRenderEngine(), settingsFilePath: Path.Combine(dir, "settings.json"));
            var win = new MainWindow { DataContext = vm };
            win.Show();

            await vm.LoadFileAsync(pptxPath);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsPresentationWorkspaceActive);
            Assert.True(vm.ShowPresentationTab);
            Assert.NotNull(win.GetVisualDescendants().OfType<PresentationViewerView>().FirstOrDefault());

            await vm.LoadFileAsync(xlsxPath);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsSpreadsheetWorkspaceActive);
            var sheetView = win.GetVisualDescendants().OfType<SpreadsheetEditorView>().FirstOrDefault();
            Assert.NotNull(sheetView);
            Assert.NotNull(sheetView.FindControl<TextBox>("FormulaBarInput"));

            win.Close();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
