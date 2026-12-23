using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using PdfSharpCore.Pdf;
using PdfStudio.App.Motion;
using PdfStudio.App.Themes;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.App.Views.Editors;
using PdfStudio.App.Views.Shell;
using PdfStudio.Rendering.Pdfium;
using Xunit;

namespace PdfStudio.Tests;

public sealed class Material3ExpressiveTests
{
    [Fact]
    public void M3SpringEasing_SpatialTokens_OvershootAndSettleExact()
    {
        var fast = M3MotionTokens.SpatialFast;
        Assert.Equal(0.0, fast.Ease(0.0), 6);
        Assert.Equal(1.0, fast.Ease(1.0), 6);

        double maxFast = Enumerable.Range(0, 101).Select(i => fast.Ease(i / 100.0)).Max();
        Assert.True(maxFast > 1.04, $"Expected SpatialFast (zeta=0.6, k=800) to overshoot >1.04, got {maxFast:F4}");

        var def = M3MotionTokens.SpatialDefault;
        Assert.Equal(0.0, def.Ease(0.0), 6);
        Assert.Equal(1.0, def.Ease(1.0), 6);

        var slow = M3MotionTokens.SpatialSlow;
        Assert.Equal(0.0, slow.Ease(0.0), 6);
        Assert.Equal(1.0, slow.Ease(1.0), 6);
    }

    [Fact]
    public void M3SpringEasing_EffectsTokens_AreMonotonicWithZeroOvershoot()
    {
        M3SpringEasing[] effects =
        [
            M3MotionTokens.EffectsFast,
            M3MotionTokens.EffectsDefault,
            M3MotionTokens.EffectsSlow
        ];

        foreach (var easing in effects)
        {
            Assert.Equal(0.0, easing.Ease(0.0), 6);
            Assert.Equal(1.0, easing.Ease(1.0), 6);

            double prev = 0.0;
            for (int i = 1; i <= 100; i++)
            {
                double val = easing.Ease(i / 100.0);
                Assert.InRange(val, 0.0, 1.0001);
                Assert.True(val >= prev - 1e-6, $"Expected monotonic Effects spring at i={i}: {val:F6} < {prev:F6}");
                prev = val;
            }
        }
    }

    [AvaloniaFact]
    public async Task StatusBar_HeightAndZoomSlider_DoNotClip()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioM3Status_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var pdfPath = CreateTempPdf(tempDir, "status.pdf");
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            window.Show();
            await vm.LoadFileAsync(pdfPath);
            window.UpdateLayout();

            var statusBar = window.FindControl<StatusBarView>("StatusBar");
            Assert.NotNull(statusBar);
            Assert.True(statusBar.Bounds.Height >= 32, $"Expected StatusBar height >= 32, got {statusBar.Bounds.Height}");

            var slider = statusBar.GetVisualDescendants().OfType<Slider>().FirstOrDefault(s => s.Classes.Contains("m3-zoom-slider"));
            Assert.NotNull(slider);
            Assert.True(slider.Bounds.Height <= statusBar.Bounds.Height, $"Zoom slider ({slider.Bounds.Height}) clips inside StatusBar ({statusBar.Bounds.Height})");

            window.Close();
        }
        finally
        {
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task RibbonContextualTabs_HaveNoDuplicateActiveClass()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioM3Tabs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var pdfPath = CreateTempPdf(tempDir, "tabs.pdf");
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            window.Show();
            await vm.LoadFileAsync(pdfPath);
            window.UpdateLayout();

            var ribbonTabs = window.GetVisualDescendants()
                .OfType<Button>()
                .Where(b => b.Classes.Contains("ribbon-tab") && b.IsVisible)
                .ToList();

            var activeTabs = ribbonTabs.Where(b => b.Classes.Contains("active")).ToList();
            Assert.Single(activeTabs);

            var contextualPdfTab = ribbonTabs.FirstOrDefault(b => b.Classes.Contains("contextual") && Equals(b.CommandParameter, "PdfTools"));
            Assert.NotNull(contextualPdfTab);
            Assert.DoesNotContain("active", contextualPdfTab.Classes);

            vm.SelectRibbonTabCommand.Execute("PdfTools");
            window.UpdateLayout();

            Assert.Contains("active", contextualPdfTab.Classes);
            activeTabs = ribbonTabs.Where(b => b.Classes.Contains("active")).ToList();
            Assert.Single(activeTabs);

            window.Close();
        }
        finally
        {
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task NavigationRail_CollapsesAndExpandsCleanly_AndPresentationHasSingleNavPane()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioM3Rail_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            window.Show();

            var workspaceGrid = window.FindControl<Grid>("WorkspaceGrid");
            Assert.NotNull(workspaceGrid);
            Assert.Equal(0.0, workspaceGrid.ColumnDefinitions[0].Width.Value);

            var presTab = new PresentationWorkspaceViewModel(Path.Combine(tempDir, "deck.pptx"));
            vm.OpenTabs.Add(presTab);
            await vm.SwitchTabCommand.ExecuteAsync(presTab);
            window.UpdateLayout();

            // Expanded nav rail width >= 200 and PresentationViewerView has single-column content (no duplicate 172px rail)
            Assert.True(vm.IsLeftNavVisible);
            Assert.True(workspaceGrid.ColumnDefinitions[0].Width.Value >= 200);
            Assert.True(vm.ShowPresentationSlideThumbnails);

            var presView = window.GetVisualDescendants().OfType<PresentationViewerView>().FirstOrDefault();
            Assert.NotNull(presView);
            var innerGrid = Assert.IsType<Grid>(presView.Content);
            Assert.Empty(innerGrid.ColumnDefinitions);

            // Collapse left rail -> 56px icon rail
            vm.IsLeftPanelOpen = false;
            window.UpdateLayout();
            Assert.True(vm.IsLeftRailCollapsed);
            Assert.Equal(56.0, workspaceGrid.ColumnDefinitions[0].Width.Value);

            // Expand again -> >= 200px
            vm.SelectNavDestinationCommand.Execute("Results");
            window.UpdateLayout();
            Assert.True(vm.IsLeftNavVisible);
            Assert.True(workspaceGrid.ColumnDefinitions[0].Width.Value >= 200);
            Assert.Equal(NavigationPaneTabKind.Results, vm.ActiveNavigationTab);

            // Close tab -> column 0 width 0
            await vm.CloseTabCommand.ExecuteAsync(presTab);
            window.UpdateLayout();
            Assert.Equal(0.0, workspaceGrid.ColumnDefinitions[0].Width.Value);

            window.Close();
        }
        finally
        {
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task DisabledButtons_UseCleanM3DisabledForegroundAndNoGrayBackground()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioM3Disabled_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
            window.Show();
            window.UpdateLayout();

            var disabledQat = window.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(b => b.Classes.Contains("qat-btn") && !b.IsEnabled);
            Assert.NotNull(disabledQat);
            Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(disabledQat.Background).Color);

            Assert.True(window.TryFindResource("M3DisabledContentBrush", out var disabledFg));
            Assert.Equal(
                Assert.IsAssignableFrom<ISolidColorBrush>(disabledFg).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(disabledQat.Foreground).Color);

            window.Close();
        }
        finally
        {
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task RibbonFormattingButtons_HaveSufficientContentWidth_NoClipping()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioM3RibbonClip_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm, Width = 1360, Height = 860 };
            window.Show();
            await vm.NewRichDocumentCommand.ExecuteAsync(null);
            window.UpdateLayout();

            var ribbon = window.GetVisualDescendants().OfType<RibbonBarView>().FirstOrDefault();
            Assert.NotNull(ribbon);

            var visibleButtons = ribbon.GetVisualDescendants()
                .OfType<Button>()
                .Where(b => b.IsVisible && b.Bounds.Width > 0)
                .ToList();
            Assert.NotEmpty(visibleButtons);

            foreach (var btn in visibleButtons)
            {
                double contentWidth = btn.Bounds.Width - btn.Padding.Left - btn.Padding.Right;
                Assert.True(
                    contentWidth >= 12.0,
                    $"Ribbon button clipped: Name='{btn.Name}' Classes='{string.Join(" ", btn.Classes)}' Width={btn.Bounds.Width} Padding={btn.Padding} ContentWidth={contentWidth}");
            }

            window.Close();
        }
        finally
        {
            ThemeManager.ApplyTheme(ThemeManager.ExpressiveLight);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    private static string CreateTempPdf(string dir, string name)
    {
        string path = Path.Combine(dir, name);
        using var doc = new PdfDocument();
        var p = doc.AddPage();
        p.Width = 612;
        p.Height = 792;
        doc.Save(path);
        return path;
    }
}
