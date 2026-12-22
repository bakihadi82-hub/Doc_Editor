using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using PdfStudio.App.Services;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.App.Views.Dialogs;
using PdfStudio.App.Views.Shell;
using PdfStudio.Core.Documents;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Rendering;
using PdfStudio.Editing.PdfSharp;
using PdfStudio.Rendering.Pdfium;
using SkiaSharp;
using Xunit;

namespace PdfStudio.Tests;

public sealed class Phase0ArchitectureTests
{
    [Fact]
    public void DocumentFormatRegistry_SupportsAllBuiltInExtensions_AndAllowsCustomRegistration()
    {
        var registry = DocumentFormatRegistration.CreateDefaultRegistry();

        string[] expectedExtensions =
        [
            ".pdf", ".xlsx", ".csv", ".tsv", ".docx",
            ".md", ".txt", ".json", ".xml", ".log",
            ".png", ".jpg", ".jpeg", ".webp", ".bmp"
        ];

        foreach (string ext in expectedExtensions)
        {
            Assert.True(registry.IsSupportedFile($"sample{ext}"), $"Expected {ext} to be supported.");
            Assert.True(registry.TryDescribe($"sample{ext}", out var desc));
            Assert.NotNull(desc);
            Assert.Equal(ext, desc!.Extension);
            Assert.NotEqual(WorkspaceCapabilities.None, desc.DefaultCapabilities);
        }

        Assert.False(registry.IsSupportedFile("archive.unknownext"));
        Assert.False(registry.TryCreateWorkspace("archive.unknownext", out _));
        Assert.Throws<NotSupportedException>(() => registry.CreateWorkspace("archive.unknownext"));

        var pdfDesc = registry.Describe("report.PDF");
        Assert.Equal(DocumentFormatKind.Pdf, pdfDesc.Kind);
        Assert.True(pdfDesc.DefaultCapabilities.HasFlag(WorkspaceCapabilities.HasPdfTools));

        // Custom format registration works cleanly
        var customDesc = new DocumentFormatDescriptor(
            DocumentFormatKind.MarkdownText,
            "YAML",
            "#5B5FC7",
            "YAML Document",
            ".yaml",
            WorkspaceCapabilities.CanEditText | WorkspaceCapabilities.CanSearch,
            "Config");
        registry.RegisterFormat(customDesc);
        Assert.True(registry.IsSupportedFile("config.yaml"));
        Assert.Equal("YAML", registry.Describe("config.yaml").BadgeText);
        Assert.True(registry.TryCreateWorkspace("config.yaml", out var customWorkspace));
        Assert.IsType<MarkdownTextWorkspaceViewModel>(customWorkspace);
    }

    [Fact]
    public async Task AllWorkspaces_ImplementIDocumentWorkspace_CapabilitiesStatusOutlineSearchAndDuplicate()
    {
        var ct = TestContext.Current.CancellationToken;

        // PDF workspace
        var pdf = new PdfWorkspaceViewModel("doc.pdf");
        IDocumentWorkspace pdfWs = pdf;
        pdf.SetPdfOutline([new PdfOutlineNode("Chapter 1", 0, [new PdfOutlineNode("Section 1.1", 1, [])])]);
        Assert.True(pdfWs.Capabilities.HasFlag(WorkspaceCapabilities.HasPdfTools));
        Assert.True(pdfWs.Capabilities.HasFlag(WorkspaceCapabilities.HasPages));
        Assert.Equal("PDF", pdfWs.StatusSnapshot.FormatLabel);
        Assert.Equal(1, pdfWs.StatusSnapshot.CurrentPage);
        Assert.Single(pdfWs.NavigationOutline);
        Assert.Single(pdfWs.NavigationOutline[0].ChildNodes);
        Assert.Equal("Section 1.1", pdfWs.NavigationOutline[0].ChildNodes[0].Title);
        pdfWs.ApplyZoom(150);
        Assert.Equal(150, pdf.ZoomPercent);
        Assert.IsType<PdfWorkspaceViewModel>(pdf.CreateDuplicate("doc_copy.pdf"));

        // RichDoc workspace
        var rich = new RichDocWorkspaceViewModel("spec.docx");
        var model = new RichDocModel();
        model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Heading1, Text = "Overview" });
        model.Blocks.Add(new RichDocBlock { Kind = RichDocBlockKind.Paragraph, Text = "Hello world alpha alpha" });
        rich.LoadFromModel(model);
        IDocumentWorkspace richWs = rich;
        Assert.True(richWs.Capabilities.HasFlag(WorkspaceCapabilities.CanFormatRichText));
        Assert.Equal(5, richWs.StatusSnapshot.WordCount);
        Assert.Single(richWs.NavigationOutline);
        Assert.Equal("Overview", richWs.NavigationOutline[0].Title);
        var richFind = await richWs.FindAsync(new SearchQuery("alpha"), ct);
        Assert.Equal(1, richFind.TotalMatches);
        int richReplaced = await richWs.ReplaceAsync(new SearchQuery("alpha"), "beta", replaceAll: true, ct);
        Assert.Equal(2, richReplaced);
        Assert.IsType<RichDocWorkspaceViewModel>(rich.CreateDuplicate("spec_copy.docx"));

        // Spreadsheet workspace
        var sheet = new SpreadsheetWorkspaceViewModel("budget.xlsx");
        var wb = new SpreadsheetWorkbookData();
        wb.Sheets.Add(new SpreadsheetSheetData { Name = "Q1", Rows = { new List<string> { "Item", "Value" }, new List<string> { "Tax", "100" } } });
        wb.Sheets.Add(new SpreadsheetSheetData { Name = "Q2", Rows = { new List<string> { "Item", "Value" } } });
        sheet.LoadFromWorkbook(wb);
        IDocumentWorkspace sheetWs = sheet;
        Assert.True(sheetWs.Capabilities.HasFlag(WorkspaceCapabilities.HasFormulaBar));
        Assert.Equal(2, sheetWs.NavigationOutline.Count);
        Assert.Equal("Q1", sheetWs.NavigationOutline[0].Title);
        Assert.Equal("Q1!A1", sheetWs.StatusSnapshot.SelectionOrPositionLabel);
        var sheetFind = await sheetWs.FindAsync(new SearchQuery("Tax"), ct);
        Assert.Equal(1, sheetFind.TotalMatches);
        int sheetReplaced = await sheetWs.ReplaceAsync(new SearchQuery("Tax"), "Duty", replaceAll: false, ct);
        Assert.Equal(1, sheetReplaced);
        Assert.IsType<SpreadsheetWorkspaceViewModel>(sheet.CreateDuplicate("budget_copy.xlsx"));

        // Markdown workspace
        var md = new MarkdownTextWorkspaceViewModel("readme.md");
        md.SetInitialText("# Intro\n\n## Details\n\nfoo bar foo\n");
        IDocumentWorkspace mdWs = md;
        Assert.True(mdWs.Capabilities.HasFlag(WorkspaceCapabilities.HasSplitPreview));
        Assert.Equal(2, mdWs.NavigationOutline.Count);
        Assert.Equal(0, mdWs.NavigationOutline[0].Level);
        Assert.Equal(1, mdWs.NavigationOutline[1].Level);
        Assert.StartsWith("UTF-8", mdWs.StatusSnapshot.EncodingLabel);
        Assert.True(mdWs.StatusSnapshot.WordCount >= 5);
        var mdFind = await mdWs.FindAsync(new SearchQuery("foo"), ct);
        Assert.Equal(2, mdFind.TotalMatches);
        mdWs.NextSearchMatch();
        Assert.Equal(1, mdWs.CurrentSearchSummary.ActiveMatchIndex);
        Assert.Equal(2, await mdWs.ReplaceAsync(new SearchQuery("foo"), "baz", replaceAll: true, ct));
        Assert.IsType<MarkdownTextWorkspaceViewModel>(md.CreateDuplicate("readme_copy.md"));

        // Image workspace
        using var bmp = new SKBitmap(64, 32, SKColorType.Bgra8888, SKAlphaType.Premul);
        var img = new ImageWorkspaceViewModel("banner.png");
        img.LoadBitmap(bmp);
        IDocumentWorkspace imgWs = img;
        Assert.True(imgWs.Capabilities.HasFlag(WorkspaceCapabilities.HasImageTools));
        Assert.True(imgWs.Capabilities.HasFlag(WorkspaceCapabilities.CanZoom));
        Assert.Equal("64 × 32 px", imgWs.StatusSnapshot.SelectionOrPositionLabel);
        imgWs.ApplyZoom(200);
        Assert.Equal(200.0, imgWs.StatusSnapshot.ZoomPercent);
        await using var imgDup = img.CreateDuplicate("banner_copy.png");
        Assert.IsType<ImageWorkspaceViewModel>(imgDup);
        await imgWs.DisposeAsync();
    }

    [Fact]
    public async Task DependencyInjection_ResolvesFormatRegistryAndWorkspaceController()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IPdfRenderEngine, PdfiumRenderEngine>();
        services.AddSingleton<IPdfEditorService, PdfSharpEditorService>();
        services.AddSingleton<IDocumentFormatRegistry>(_ => DocumentFormatRegistration.CreateDefaultRegistry());
        services.AddSingleton<MainWindowViewModel>();

        await using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<IDocumentFormatRegistry>();
        var vm = provider.GetRequiredService<MainWindowViewModel>();

        Assert.Same(registry, vm.FormatRegistry);
        IWorkspaceController controller = vm;
        Assert.Null(controller.ActiveWorkspace);
        Assert.Empty(controller.OpenWorkspaces);
        Assert.Equal(WorkspaceCapabilities.None, controller.ActiveCapabilities);
        Assert.Equal("Ready", controller.ActiveStatusSnapshot.SummaryText);
    }

    [AvaloniaFact]
    public async Task MainWindow_ComposesAllDecomposedShellAndDialogViews_AndTogglesModals()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP0Win_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            var window = new MainWindow { DataContext = vm };
            window.Show();
            window.UpdateLayout();

            var descendants = window.GetVisualDescendants().ToList();

            // Shell views
            Assert.Contains(descendants, d => d is TitleBarView);
            Assert.Contains(descendants, d => d is RibbonBarView);
            Assert.Contains(descendants, d => d is ClassicMenuBarView);
            Assert.Contains(descendants, d => d is DocumentTabStripView);
            Assert.Contains(descendants, d => d is NavigationPaneView);
            Assert.Contains(descendants, d => d is StartWorkspaceView);
            Assert.Contains(descendants, d => d is PdfCanvasOverlayView);
            Assert.Contains(descendants, d => d is StatusBarView);
            Assert.Contains(descendants, d => d is InspectorPaneView);
            Assert.Contains(descendants, d => d is BackstageView);

            // Dialog views
            Assert.Contains(descendants, d => d is FindReplaceBarView);
            var sigDialog = Assert.Single(descendants.OfType<SignatureDialogView>());
            var pwdDialog = Assert.Single(descendants.OfType<PasswordDialogView>());
            var cmdDialog = Assert.Single(descendants.OfType<CommandPaletteDialogView>());
            var themeDialog = Assert.Single(descendants.OfType<ThemePickerDialogView>());
            var unsavedDialog = Assert.Single(descendants.OfType<UnsavedChangesDialogView>());
            var errDialog = Assert.Single(descendants.OfType<ErrorDialogView>());
            var newTabDialog = Assert.Single(descendants.OfType<NewTabMenuDialogView>());
            var allTabsDialog = Assert.Single(descendants.OfType<AllTabsDropdownDialogView>());

            // Closed modals must not intercept hit-testing
            Assert.False(sigDialog.IsHitTestVisible);
            Assert.False(pwdDialog.IsHitTestVisible);
            Assert.False(cmdDialog.IsHitTestVisible);
            Assert.False(themeDialog.IsHitTestVisible);
            Assert.False(unsavedDialog.IsHitTestVisible);
            Assert.False(errDialog.IsHitTestVisible);
            Assert.False(newTabDialog.IsHitTestVisible);
            Assert.False(allTabsDialog.IsHitTestVisible);

            // Toggle modals on/off and verify hit-test visibility follows state
            vm.ToggleCommandPaletteCommand.Execute(null);
            Assert.True(cmdDialog.IsHitTestVisible);
            vm.CloseCommandPaletteCommand.Execute(null);
            Assert.False(cmdDialog.IsHitTestVisible);

            vm.ToggleThemePickerCommand.Execute(null);
            Assert.True(themeDialog.IsHitTestVisible);
            vm.CloseThemePickerCommand.Execute(null);
            Assert.False(themeDialog.IsHitTestVisible);

            vm.ShowErrorDialog("Phase 0 test error");
            Assert.True(errDialog.IsHitTestVisible);
            vm.CloseErrorModalCommand.Execute(null);
            Assert.False(errDialog.IsHitTestVisible);

            vm.ToggleNewTabMenuCommand.Execute(null);
            Assert.True(newTabDialog.IsHitTestVisible);
            vm.ToggleNewTabMenuCommand.Execute(null);
            Assert.False(newTabDialog.IsHitTestVisible);

            window.Close();
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
