using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PdfStudio.App.Controls.RichText;
using PdfStudio.App.Motion;
using PdfStudio.App.Themes;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.App.Views.Dialogs;
using PdfStudio.App.Views.Editors;
using PdfStudio.App.Views.Shell;
using PdfStudio.Core.Documents.Flow;
using PdfStudio.Core.Formats.Pptx;
using PdfStudio.Rendering.Pdfium;
using SkiaSharp;
using Xunit;

namespace PdfStudio.Tests;

public sealed class StabilityThemeAndMotionRegressionTests
{
    private static double RelativeLuminance(Color c) =>
        (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static void PumpFrame(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        _ = window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitForTransitionAsync(Window window, int durationMs = 450)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < durationMs)
        {
            await Task.Delay(25);
            PumpFrame(window);
        }
    }

    [AvaloniaFact]
    public async Task RichDoc_TypingFormattingTablesRulersScrollUndoRedo_WithFullRenderFrames_NeverThrows()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioRegRich_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            window.Show();
            await vm.NewRichDocumentCommand.ExecuteAsync(null);
            PumpFrame(window);

            var rich = vm.ActiveRichDocTab;
            Assert.NotNull(rich);

            var richView = window.GetVisualDescendants().OfType<RichDocEditorView>().FirstOrDefault();
            Assert.NotNull(richView);
            var scroller = richView.FindControl<ScrollViewer>("DocumentScrollViewer");
            Assert.NotNull(scroller);

            // Real typing + newlines + backspace/delete across full render passes
            rich.InsertTextAtCaret("Hello Material 3 Expressive!", isTyping: true);
            PumpFrame(window);
            rich.InsertNewLine();
            rich.InsertTextAtCaret("Second paragraph with formatting.", isTyping: true);
            rich.ToggleBoldCommand.Execute(null);
            rich.ToggleBulletListCommand.Execute(null);
            PumpFrame(window);
            rich.DeleteBackward();
            rich.DeleteForward();
            PumpFrame(window);

            // Insert table, type in cell, add row
            rich.InsertTableCommand.Execute(null);
            PumpFrame(window);
            rich.InsertTextAtCaret("Cell A1", isTyping: true);
            rich.AddTableRowCommand.Execute(null);
            PumpFrame(window);

            // Scroll, toggle ruler units, zoom
            scroller.Offset = new Vector(0, 120);
            vm.MeasurementUnits = "Centimeters";
            rich.ApplyZoom(140);
            PumpFrame(window);

            vm.MeasurementUnits = "Inches";
            rich.ApplyZoom(90);
            scroller.Offset = new Vector(0, 0);
            PumpFrame(window);

            // Undo & Redo
            rich.Undo();
            PumpFrame(window);
            rich.Undo();
            PumpFrame(window);
            rich.Redo();
            PumpFrame(window);

            window.Close();
        }
        finally
        {
            M3MotionSettings.ReduceMotion = false;
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task MultiFormat_TabSwitching_ThemeToggling_Dialogs_AndResizing_NeverThrows()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioRegMulti_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1360, Height = 860 };
            window.Show();

            await vm.NewRichDocumentCommand.ExecuteAsync(null);
            var richTab = vm.ActiveRichDocTab!;
            richTab.InsertTextAtCaret("Mispelled wrd for spell dialog.", isTyping: false);

            await vm.NewSpreadsheetDocumentCommand.ExecuteAsync(null);
            var sheetTab = vm.ActiveTab!;

            await vm.NewMarkdownDocumentCommand.ExecuteAsync(null);
            var mdTab = Assert.IsType<MarkdownTextWorkspaceViewModel>(vm.ActiveTab);
            mdTab.SetInitialText("# Heading\n\nSome **bold** text with `code`.\n\n```csharp\nvar x = 1;\n```");
            mdTab.SetSplitPreviewModeCommand.Execute(null);
            mdTab.UpdateTextFromEditor(mdTab.TextContent + "\nEdited line.");

            await vm.NewBlankPdfDocumentCommand.ExecuteAsync(null);
            var pdfTab = vm.ActiveTab!;

            var presTab = new PresentationWorkspaceViewModel(Path.Combine(tempDir, "deck.pptx"));
            var deck = new PptxPresentationData { SlideWidthPx = 960, SlideHeightPx = 540 };
            var slide1 = new PptxSlideData { SlideNumber = 1, Title = "Slide One", SpeakerNotes = "Notes 1" };
            slide1.Elements.Add(new PptxSlideElement { X = 40, Y = 40, Width = 400, Height = 80, FillHex = "#E2E8F0" });
            var slide2 = new PptxSlideData { SlideNumber = 2, Title = "Slide Two", SpeakerNotes = "Notes 2" };
            deck.Slides.Add(slide1);
            deck.Slides.Add(slide2);
            presTab.LoadDeck(deck);
            presTab.IsLoaded = true;
            vm.OpenTabs.Add(presTab);

            var imgTab = new ImageWorkspaceViewModel(Path.Combine(tempDir, "sample.png"));
            using var sampleBmp = new SKBitmap(64, 64);
            using (var c = new SKCanvas(sampleBmp)) c.Clear(new SKColor(0x52, 0x56, 0xC8));
            imgTab.LoadBitmap(sampleBmp);
            imgTab.IsLoaded = true;
            vm.OpenTabs.Add(imgTab);

            DocumentTabViewModel[] tabs = [richTab, sheetTab, mdTab, pdfTab, presTab, imgTab];
            foreach (var tab in tabs)
            {
                await vm.SwitchTabCommand.ExecuteAsync(tab);
                if (tab is ImageWorkspaceViewModel im)
                {
                    im.ToggleCropModeCommand.Execute(null);
                    PumpFrame(window);
                    im.CancelCropCommand.Execute(null);
                    im.OpenResizePanelCommand.Execute(null);
                    PumpFrame(window);
                    im.CancelResizeCommand.Execute(null);
                }
                PumpFrame(window);
            }

            // Theme toggles + resize sweeps
            ThemePreset[] presets =
            [
                ThemeManager.ExpressiveLight,
                ThemeManager.ExpressiveDark,
                ThemeManager.WarmSage,
                ThemeManager.ExpressiveLight
            ];
            foreach (var preset in presets)
            {
                vm.SelectThemeCommand.Execute(preset);
                PumpFrame(window);
            }

            window.Width = 960;
            window.Height = 640;
            PumpFrame(window);

            // Switch back to RichDoc and open/close Spelling & WordCount dialogs
            await vm.SwitchTabCommand.ExecuteAsync(richTab);
            richTab.OpenSpellingDialogCommand.Execute(null);
            PumpFrame(window);
            richTab.CloseSpellingDialogCommand.Execute(null);

            richTab.OpenWordCountDialogCommand.Execute(null);
            PumpFrame(window);
            richTab.CloseWordCountDialogCommand.Execute(null);
            PumpFrame(window);

            window.Close();
        }
        finally
        {
            M3MotionSettings.ReduceMotion = false;
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ThemeConsistency_LightAndDark_NoWhiteRulers_NoHarshBlackDesk_NoFluentHoverBleed()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioRegTheme_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            window.Show();

            await vm.NewMarkdownDocumentCommand.ExecuteAsync(null);
            var mdTab = Assert.IsType<MarkdownTextWorkspaceViewModel>(vm.ActiveTab);
            mdTab.SetInitialText("# Dark Mode Heading\n\nBody paragraph with `inline code`.");
            mdTab.SetSplitPreviewModeCommand.Execute(null);

            vm.SelectThemeCommand.Execute(ThemeManager.ExpressiveDark);
            PumpFrame(window);

            // 1. Ruler active margin must be dark slate (not white)
            Assert.True(window.TryFindResource("RulerActiveMarginBrush", window.ActualThemeVariant, out var rulerRes));
            var rulerColor = Assert.IsAssignableFrom<ISolidColorBrush>(rulerRes).Color;
            double rulerLum = RelativeLuminance(rulerColor);
            Assert.True(rulerLum < 0.35, $"Expected dark ruler active margin (lum < 0.35), got {rulerColor} (lum={rulerLum:F3})");

            // 2. Desk canvas background must be low-glare slate (not pure black)
            Assert.True(window.TryFindResource("DeskCanvasBackgroundBrush", window.ActualThemeVariant, out var deskRes));
            var deskColor = Assert.IsAssignableFrom<ISolidColorBrush>(deskRes).Color;
            double deskLum = RelativeLuminance(deskColor);
            Assert.InRange(deskLum, 0.08, 0.22);

            // 3. No M3 button class should instantiate FluentTheme's PART_ContentPresenter
            string[] m3ButtonClasses = ["qat-btn", "ribbon-tab", "ribbon-btn", "m3-filled", "m3-tonal", "m3-outlined"];
            var m3Buttons = window.GetVisualDescendants()
                .OfType<Button>()
                .Where(b => m3ButtonClasses.Any(cls => b.Classes.Contains(cls)))
                .ToList();
            Assert.NotEmpty(m3Buttons);

            foreach (var btn in m3Buttons)
            {
                var stockPresenter = btn.GetVisualDescendants()
                    .OfType<Control>()
                    .FirstOrDefault(c => c.Name == "PART_ContentPresenter");
                Assert.True(
                    stockPresenter is null,
                    $"Button '{string.Join(" ", btn.Classes)}' still uses stock PART_ContentPresenter (causes rectangular hover bleed).");
            }

            // 4. Markdown preview text in dark mode must be light (high luminance)
            var mdView = window.GetVisualDescendants().OfType<MarkdownTextEditorView>().FirstOrDefault();
            Assert.NotNull(mdView);
            var previewHost = mdView.FindControl<StackPanel>("PreviewHost");
            Assert.NotNull(previewHost);
            var previewText = previewHost.GetVisualDescendants().OfType<SelectableTextBlock>().FirstOrDefault();
            Assert.NotNull(previewText);
            var fgColor = Assert.IsAssignableFrom<ISolidColorBrush>(previewText.Foreground).Color;
            double fgLum = RelativeLuminance(fgColor);
            Assert.True(fgLum > 0.65, $"Expected light Markdown preview text in Dark mode (lum > 0.65), got {fgColor} (lum={fgLum:F3})");

            window.Close();
        }
        finally
        {
            M3MotionSettings.ReduceMotion = false;
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task M3ExpressiveMotion_GlidingIndicators_RepeatedOpenEntrances_AndInstantCommandPalette()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioRegMotion_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1360, Height = 860 };
            window.Show();
            await vm.NewBlankPdfDocumentCommand.ExecuteAsync(null);
            await vm.NewRichDocumentCommand.ExecuteAsync(null);
            PumpFrame(window);

            // 1. Ribbon gliding indicator tracks Home -> Layout -> View and hides on contextual chip
            var ribbon = window.GetVisualDescendants().OfType<RibbonBarView>().FirstOrDefault();
            Assert.NotNull(ribbon);
            var ribbonIndicator = ribbon.FindControl<Border>("ActiveRibbonTabIndicator");
            Assert.NotNull(ribbonIndicator);

            vm.SelectRibbonTabCommand.Execute("Home");
            PumpFrame(window);
            Assert.Equal(1.0, ribbonIndicator.Opacity, 2);
            double homeX = (ribbonIndicator.RenderTransform as TransformOperations)?.Value.M31 ?? 0.0;

            vm.SelectRibbonTabCommand.Execute("Layout");
            PumpFrame(window);
            double layoutMidX = (ribbonIndicator.RenderTransform as TransformOperations)?.Value.M31 ?? 0.0;
            Assert.True(layoutMidX > homeX, $"Expected Ribbon indicator to start gliding right: homeX={homeX:F1}, layoutMidX={layoutMidX:F1}");
            await WaitForTransitionAsync(window);
            double layoutX = (ribbonIndicator.RenderTransform as TransformOperations)?.Value.M31 ?? 0.0;
            Assert.True(layoutX > homeX + 20, $"Expected Ribbon indicator to settle right: homeX={homeX:F1}, layoutX={layoutX:F1}");

            vm.SelectRibbonTabCommand.Execute("View");
            await WaitForTransitionAsync(window);
            double viewX = (ribbonIndicator.RenderTransform as TransformOperations)?.Value.M31 ?? 0.0;
            Assert.True(viewX > layoutX + 20, $"Expected Ribbon indicator to glide further right: layoutX={layoutX:F1}, viewX={viewX:F1}");

            await vm.SwitchTabCommand.ExecuteAsync(vm.OpenTabs[0]); // PDF tab
            vm.SelectRibbonTabCommand.Execute("PdfTools");
            await WaitForTransitionAsync(window, 250);
            Assert.Equal(0.0, ribbonIndicator.Opacity, 2);

            // 2. Backstage gliding pill tracks Home -> New -> Options
            vm.OpenBackstageCommand.Execute("Home");
            PumpFrame(window);
            var backstage = window.GetVisualDescendants().OfType<BackstageView>().FirstOrDefault();
            Assert.NotNull(backstage);
            var bsIndicator = backstage.FindControl<Border>("ActiveBackstageIndicator");
            Assert.NotNull(bsIndicator);
            Assert.Equal(1.0, bsIndicator.Opacity, 2);
            double bsHomeY = (bsIndicator.RenderTransform as TransformOperations)?.Value.M32 ?? 0.0;

            vm.SelectBackstagePageCommand.Execute("New");
            await WaitForTransitionAsync(window);
            double bsNewY = (bsIndicator.RenderTransform as TransformOperations)?.Value.M32 ?? 0.0;
            Assert.True(bsNewY > bsHomeY + 10, $"Expected Backstage pill to glide down: homeY={bsHomeY:F1}, newY={bsNewY:F1}");

            vm.SelectBackstagePageCommand.Execute("Options");
            await WaitForTransitionAsync(window);
            double bsOptionsY = (bsIndicator.RenderTransform as TransformOperations)?.Value.M32 ?? 0.0;
            Assert.True(bsOptionsY > bsNewY + 100, $"Expected Backstage pill to glide down to Options: newY={bsNewY:F1}, optionsY={bsOptionsY:F1}");
            vm.CloseBackstageCommand.Execute(null);
            PumpFrame(window);

            // 3. Repeat opens re-trigger M3Motion entrance on ThemePicker & WordCount dialogs
            var themePicker = window.GetVisualDescendants().OfType<ThemePickerDialogView>().FirstOrDefault();
            Assert.NotNull(themePicker);
            var themeCard = themePicker.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(b => b.Classes.Contains("m3-popover-card"));
            Assert.NotNull(themeCard);

            vm.IsThemePickerOpen = true;
            PumpFrame(window);
            vm.IsThemePickerOpen = false;
            PumpFrame(window);
            vm.IsThemePickerOpen = true;
            PumpFrame(window);
            Assert.True(
                M3Motion.GetEntranceTriggerCount(themeCard) >= 2,
                $"Expected ThemePicker card entrance trigger count >= 2, got {M3Motion.GetEntranceTriggerCount(themeCard)}");
            vm.IsThemePickerOpen = false;

            await vm.SwitchTabCommand.ExecuteAsync(vm.OpenTabs[1]); // RichDoc tab
            var rich = vm.ActiveRichDocTab!;
            var wcDialog = window.GetVisualDescendants().OfType<WordCountDialogView>().FirstOrDefault();
            Assert.NotNull(wcDialog);
            var wcCard = wcDialog.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(b => b.Classes.Contains("office-dialog-card"));
            Assert.NotNull(wcCard);

            rich.OpenWordCountDialogCommand.Execute(null);
            PumpFrame(window);
            rich.CloseWordCountDialogCommand.Execute(null);
            PumpFrame(window);
            rich.OpenWordCountDialogCommand.Execute(null);
            PumpFrame(window);
            Assert.True(
                M3Motion.GetEntranceTriggerCount(wcCard) >= 2,
                $"Expected WordCount card entrance trigger count >= 2, got {M3Motion.GetEntranceTriggerCount(wcCard)}");
            rich.CloseWordCountDialogCommand.Execute(null);

            // 4. CommandPalette stays instant (0ms — EntrancePreset.None)
            var cmdPalette = window.GetVisualDescendants().OfType<CommandPaletteDialogView>().FirstOrDefault();
            Assert.NotNull(cmdPalette);
            foreach (var b in cmdPalette.GetVisualDescendants().OfType<Border>())
            {
                Assert.Equal(M3EntrancePreset.None, M3Motion.GetEntrancePreset(b));
            }
            Assert.Equal(M3EntrancePreset.None, M3Motion.GetEntrancePreset(cmdPalette));

            window.Close();
        }
        finally
        {
            M3MotionSettings.ReduceMotion = false;
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Performance_RichDoc300Paragraphs_KeystrokeLayoutAndCulledRender_UsesBlockCache()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioRegPerf_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            window.Show();
            await vm.NewRichDocumentCommand.ExecuteAsync(null);
            var rich = vm.ActiveRichDocTab!;

            var doc = new FlowDocument();
            for (int i = 0; i < 300; i++)
            {
                doc.Blocks.Add(new FlowParagraphBlock
                {
                    PlainText = $"Paragraph {i + 1}: Fast incremental block layout caching keeps typing crisp."
                });
            }
            rich.LoadFromFlowDocument(doc);
            rich.Selection = new FlowSelection(new FlowPosition(0, 0), new FlowPosition(0, 0));
            PumpFrame(window);

            var canvas = window.GetVisualDescendants().OfType<RichDocumentCanvasControl>().FirstOrDefault();
            Assert.NotNull(canvas);

            // Warm initial cache build
            canvas.EnsureLayout(canvas.Bounds.Width);
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 30; i++)
            {
                rich.InsertTextAtCaret("a", isTyping: true);
                canvas.EnsureLayout(canvas.Bounds.Width);
            }
            sw.Stop();

            Assert.True(
                canvas.LayoutCache.LastBuildCacheHits >= 295,
                $"Expected >= 295 cached block hits on single-paragraph edit, got {canvas.LayoutCache.LastBuildCacheHits}");
            Assert.True(
                sw.ElapsedMilliseconds < 1500,
                $"Expected 30 incremental layout cycles under 1500ms, got {sw.ElapsedMilliseconds}ms");

            window.Close();
        }
        finally
        {
            M3MotionSettings.ReduceMotion = false;
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
