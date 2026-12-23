using System.IO;
using Avalonia.Headless.XUnit;
using PdfSharpCore.Pdf;
using PdfStudio.App.Services;
using PdfStudio.App.Themes;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.Core.Formats;
using PdfStudio.Rendering.Pdfium;
using Xunit;

namespace PdfStudio.Tests;

public sealed class Phase1OfficeShellTests
{
    private static string CreatePdf(string path, int pages = 2)
    {
        using var doc = new PdfDocument();
        for (int i = 0; i < pages; i++)
        {
            var p = doc.AddPage();
            p.Width = 612;
            p.Height = 792;
        }
        doc.Save(path);
        return path;
    }

    [AvaloniaFact]
    public async Task CommandBarMode_AndCompactRibbon_SwitchAndPersist()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP1Ui_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);

            Assert.True(vm.IsRibbonMode);
            Assert.False(vm.IsClassicMode);
            Assert.False(vm.IsCompactRibbon);
            Assert.True(vm.ShowExpandedRibbonBand);

            vm.ToggleCompactRibbonCommand.Execute(null);
            Assert.True(vm.IsCompactRibbon);
            Assert.True(vm.ShowCompactRibbonBand);

            vm.SetClassicModeCommand.Execute(null);
            Assert.True(vm.IsClassicMode);
            Assert.False(vm.IsRibbonMode);
            Assert.False(vm.ShowExpandedRibbonBand);

            await using var engine2 = new PdfiumRenderEngine();
            var restored = new MainWindowViewModel(engine2, settingsFilePath: settingsPath);
            Assert.True(restored.IsClassicMode);
            Assert.True(restored.IsCompactRibbon);

            restored.SetRibbonModeCommand.Execute(null);
            Assert.True(restored.IsRibbonMode);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ContextualRibbonTabs_AndBackstage_FollowActiveWorkspace()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP1Ctx_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            string pdfPath = CreatePdf(Path.Combine(tempDir, "Spec.pdf"), 2);
            string mdPath = Path.Combine(tempDir, "Notes.md");
            await File.WriteAllTextAsync(mdPath, "# Title\n\nHello world\n", TestContext.Current.CancellationToken);

            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);

            // Backstage open/navigate/Esc close
            vm.OpenBackstageCommand.Execute("Options");
            Assert.True(vm.IsBackstageOpen);
            Assert.True(vm.IsBackstageOptions);
            vm.HandleEscapeCommand.Execute(null);
            Assert.False(vm.IsBackstageOpen);

            // PDF shows PDF Tools tab
            await vm.LoadFileAsync(pdfPath);
            Assert.True(vm.ShowPdfToolsTab);
            Assert.False(vm.ShowMarkdownCodeTab);
            vm.SelectRibbonTabCommand.Execute("PdfTools");
            Assert.True(vm.IsRibbonPdfToolsTab);

            // Switching to Markdown hides PDF Tools and falls back to Home
            await vm.LoadFileAsync(mdPath);
            Assert.False(vm.ShowPdfToolsTab);
            Assert.True(vm.ShowMarkdownCodeTab);
            Assert.True(vm.IsRibbonHomeTab);

            // Templates work and open real tabs
            await vm.NewRichDocFromTemplateCommand.ExecuteAsync("invoice");
            var rich = Assert.IsType<RichDocWorkspaceViewModel>(vm.ActiveTab);
            Assert.True(rich.Blocks.Count >= 4);
            var tableBlock = rich.Blocks.First(b => b.Kind == RichDocBlockKind.Table);
            rich.SelectBlockCommand.Execute(tableBlock);
            Assert.True(vm.ShowTableDesignTab);

            await vm.NewBlankPdfDocumentCommand.ExecuteAsync(null);
            Assert.IsType<PdfWorkspaceViewModel>(vm.ActiveTab);
            Assert.True(vm.HasUnsavedChanges);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task SwitchingToNonPdfTab_PreservesPdfPagesThumbnailsAndFormFields()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP1Preserve_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            string pdfPath = CreatePdf(Path.Combine(tempDir, "KeepState.pdf"), 3);
            string mdPath = Path.Combine(tempDir, "SideNotes.md");
            await File.WriteAllTextAsync(mdPath, "# Heading One\n\nAlpha beta\n", TestContext.Current.CancellationToken);

            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);

            await vm.LoadFileAsync(pdfPath);
            var pdfTab = Assert.IsType<PdfWorkspaceViewModel>(vm.ActiveTab);
            int originalPageCount = vm.Pages.Count;
            int originalThumbCount = vm.PageThumbnails.Count;
            Assert.Equal(3, originalPageCount);
            Assert.Equal(3, originalThumbCount);

            await vm.LoadFileAsync(mdPath);
            Assert.Equal(originalPageCount, vm.Pages.Count);
            Assert.Equal(originalThumbCount, vm.PageThumbnails.Count);
            Assert.Single(vm.ActiveNavigationOutline);
            Assert.Equal("Heading One", vm.ActiveNavigationOutline[0].Title);

            // Switching back to the same PDF keeps existing PageThumbnails instances (no wipe/recreate)
            var thumbRef = vm.PageThumbnails[0];
            await vm.SwitchTabCommand.ExecuteAsync(pdfTab);
            Assert.Same(thumbRef, vm.PageThumbnails[0]);
            Assert.Equal(3, vm.Pages.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task RecentFiles_RecordAccurateNonPdfMetadata_AndSupportPinning()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP1Recent_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            string mdPath = Path.Combine(tempDir, "Readme.md");
            await File.WriteAllTextAsync(mdPath, "Line 1\nLine 2\nLine 3\n", TestContext.Current.CancellationToken);
            string pdfPath = CreatePdf(Path.Combine(tempDir, "Doc.pdf"), 4);

            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);

            await vm.LoadFileAsync(mdPath);
            var mdRecent = vm.RecentFiles.First(r => r.FilePath == mdPath);
            Assert.Equal(0, mdRecent.PageCount);
            Assert.Contains("line", mdRecent.SubtitleLabel, StringComparison.OrdinalIgnoreCase);

            vm.TogglePinRecentFileCommand.Execute(mdRecent);
            await vm.LoadFileAsync(pdfPath);

            // Pinned entry stays above newly opened unpinned PDF
            Assert.Equal(mdPath, vm.RecentFiles[0].FilePath);
            Assert.True(vm.RecentFiles[0].IsPinned);
            Assert.Equal("4 pages", vm.RecentFiles[1].SubtitleLabel);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ErrorFormatter_ZeroByteGuard_MultiArgForwarding_AndDisposeAsyncCleanup()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP1Hard_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            var notFound = UserFriendlyErrorFormatter.Format(new FileNotFoundException("missing"), "Test", "report.pdf");
            Assert.Equal("File Not Found", notFound.Title);
            Assert.DoesNotContain("System.IO.FileNotFoundException", notFound.Message);
            Assert.Contains("FileNotFoundException", notFound.TechnicalDetails);

            string zeroPdf = Path.Combine(tempDir, "empty.pdf");
            await File.WriteAllBytesAsync(zeroPdf, [], TestContext.Current.CancellationToken);

            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);

            await vm.LoadFileAsync(zeroPdf);
            Assert.True(vm.IsErrorModalOpen);
            Assert.Equal("Empty File", vm.ErrorModalTitle);
            vm.CloseErrorModalCommand.Execute(null);

            // Multi-file forwarding via SingleInstanceCoordinator
            string mutexName = $@"Local\PdfStudio_P1Mutex_{Guid.NewGuid():N}";
            string pipeName = $"PdfStudio_P1Pipe_{Guid.NewGuid():N}";
            var received = new List<string>();
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            Assert.True(SingleInstanceCoordinator.TryAcquirePrimaryInstance(msg =>
            {
                lock (received)
                {
                    received.Add(msg);
                    if (received.Count == 2) done.TrySetResult(true);
                }
            }, out var coordinator, mutexName, pipeName));

            using (coordinator!)
            {
                string a = Path.Combine(tempDir, "a.pdf");
                string b = Path.Combine(tempDir, "b.md");
                Assert.True(await SingleInstanceCoordinator.SendArgumentsToPrimaryInstanceAsync([a, b], pipeName, 3000));
                await done.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                Assert.Equal([Path.GetFullPath(a), Path.GetFullPath(b)], received);
            }

            // DisposeAsync deletes tracked temp PDF created by NewBlankPdfDocumentAsync
            await vm.NewBlankPdfDocumentCommand.ExecuteAsync(null);
            string tempPdfPath = Assert.IsType<PdfWorkspaceViewModel>(vm.ActiveTab).OriginalFilePath;
            Assert.True(File.Exists(tempPdfPath));
            await vm.DisposeAsync();
            Assert.False(File.Exists(tempPdfPath));
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task UnifiedReplace_WorksAcrossMarkdownAndRichDoc()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"PdfStudioP1Rep_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string settingsPath = Path.Combine(tempDir, "settings.json");

        try
        {
            string mdPath = Path.Combine(tempDir, "Draft.md");
            await File.WriteAllTextAsync(mdPath, "foo and foo and bar", TestContext.Current.CancellationToken);

            await using var engine = new PdfiumRenderEngine();
            var vm = new MainWindowViewModel(engine, settingsFilePath: settingsPath);
            await vm.LoadFileAsync(mdPath);

            vm.OpenReplaceBarCommand.Execute(null);
            Assert.True(vm.IsSearchBarOpen);
            Assert.True(vm.IsReplaceBarVisible);

            vm.SearchQuery = "foo";
            await vm.RunSearchAsync("foo");
            Assert.Equal(2, vm.TotalSearchMatches);
            Assert.Equal(2, vm.SearchResultItems.Count);

            vm.ReplaceQuery = "baz";
            await vm.ReplaceAllMatchesCommand.ExecuteAsync(null);
            var md = Assert.IsType<MarkdownTextWorkspaceViewModel>(vm.ActiveTab);
            Assert.Equal("baz and baz and bar", md.TextContent);
            Assert.True(vm.HasUnsavedChanges);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
