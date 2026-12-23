using System.Reflection;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfStudio.App.Services;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.App.Views.Shell.Backstage;
using PdfStudio.Core.Formats;
using PdfStudio.Rendering.Pdfium;
using Xunit;

namespace PdfStudio.Tests;

public sealed class Phase5PackagingAndShipTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PdfStudio.slnx")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string CreateTempDir(string prefix)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"PdfStudioP5_{prefix}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private sealed class FakeUpdateService : IAppUpdateService
    {
        public string CurrentVersion => "2.0.0";
        public bool IsInstalledApp => true;
        public UpdateCheckResult NextResult { get; set; } = new(UpdateCheckStatus.UpToDate, "2.0.0", null, "You're up to date (v2.0.0).");
        public bool DownloadCalled { get; private set; }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
            => Task.FromResult(NextResult);

        public Task<bool> DownloadAndApplyUpdateAsync(UpdateCheckResult checkResult, IProgress<int>? progress = null, CancellationToken ct = default)
        {
            DownloadCalled = true;
            progress?.Report(50);
            progress?.Report(100);
            return Task.FromResult(true);
        }
    }

    [AvaloniaFact]
    public async Task PreShipResilience_ZeroByteCorruptReadOnlyAndPasswordFiles_ShowGracefulDialogs()
    {
        var ct = TestContext.Current.CancellationToken;
        string dir = CreateTempDir("Resilience");
        try
        {
            await using var vm = new MainWindowViewModel(
                new PdfiumRenderEngine(),
                settingsFilePath: Path.Combine(dir, "settings.json"));

            // Zero-byte files across formats
            foreach (string ext in new[] { ".pdf", ".docx", ".xlsx", ".pptx", ".png" })
            {
                string zeroPath = Path.Combine(dir, $"empty{ext}");
                File.WriteAllBytes(zeroPath, []);
                await vm.LoadFileAsync(zeroPath);
                Assert.True(vm.IsErrorModalOpen, $"Expected friendly error modal for zero-byte {ext}");
                vm.CloseErrorModalCommand.Execute(null);
                Assert.False(vm.IsErrorModalOpen);
            }

            // Corrupted / garbage binary files
            byte[] garbage = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04, 0x55, 0xAA];
            foreach (string ext in new[] { ".pdf", ".docx", ".odt", ".xlsx", ".ods", ".pptx", ".png" })
            {
                string badPath = Path.Combine(dir, $"corrupt{ext}");
                File.WriteAllBytes(badPath, garbage);
                await vm.LoadFileAsync(badPath);
                Assert.True(vm.IsErrorModalOpen, $"Expected friendly error modal for corrupt {ext}");
                vm.CloseErrorModalCommand.Execute(null);
            }

            // Read-only markdown file opens cleanly marked Read-Only
            string roPath = Path.Combine(dir, "readonly.md");
            File.WriteAllText(roPath, "# Read Only Content");
            File.SetAttributes(roPath, FileAttributes.ReadOnly);
            try
            {
                await vm.LoadFileAsync(roPath);
                var mdTab = Assert.IsType<MarkdownTextWorkspaceViewModel>(vm.ActiveTab);
                Assert.True(mdTab.IsReadOnly);
            }
            finally
            {
                File.SetAttributes(roPath, FileAttributes.Normal);
            }

            // Password-protected PDF prompts cleanly instead of crashing
            string lockedPdf = Path.Combine(dir, "locked.pdf");
            using (var doc = new PdfDocument())
            {
                var p = doc.AddPage();
                using var gfx = XGraphics.FromPdfPage(p);
                gfx.DrawString("Secret", new XFont("Arial", 14), XBrushes.Black, 40, 40);
                doc.SecuritySettings.UserPassword = "secret";
                doc.SecuritySettings.OwnerPassword = "secret";
                doc.Save(lockedPdf);
            }
            await vm.LoadFileAsync(lockedPdf);
            Assert.True(vm.IsOpenPasswordPromptOpen);
            vm.CancelOpenPasswordCommand.Execute(null);
            Assert.False(vm.IsOpenPasswordPromptOpen);

            _ = ct;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public async Task AutoUpdaterAndOptionsPage_RenderAndHandleUpdateFlows()
    {
        string dir = CreateTempDir("Updater");
        try
        {
            var fake = new FakeUpdateService();
            await using var vm = new MainWindowViewModel(
                new PdfiumRenderEngine(),
                settingsFilePath: Path.Combine(dir, "settings.json"),
                updateService: fake);

            Assert.Equal("Version 2.0.0", vm.AppVersionDisplay);

            // Up to date
            await vm.CheckForUpdatesCommand.ExecuteAsync(null);
            Assert.False(vm.HasPendingUpdate);
            Assert.Contains("up to date", vm.UpdateStatusMessage, StringComparison.OrdinalIgnoreCase);

            // Update available -> download & apply
            fake.NextResult = new UpdateCheckResult(
                UpdateCheckStatus.UpdateAvailable,
                "2.0.0",
                "2.1.0",
                "Update available: v2.1.0 (current: v2.0.0).");
            await vm.CheckForUpdatesCommand.ExecuteAsync(null);
            Assert.True(vm.HasPendingUpdate);
            Assert.Contains("2.1.0", vm.UpdateStatusMessage);

            await vm.InstallPendingUpdateCommand.ExecuteAsync(null);
            Assert.True(fake.DownloadCalled);

            // Verify Backstage Options view hosts cleanly
            var win = new MainWindow { DataContext = vm };
            win.Show();
            vm.OpenBackstageCommand.Execute("Options");
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(win.GetVisualDescendants().OfType<BackstageOptionsPageView>().FirstOrDefault());
            win.Close();
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public async Task MainWindow_KeyBindingsCoverCoreDesktopShortcuts()
    {
        string dir = CreateTempDir("Shortcuts");
        try
        {
            await using var vm = new MainWindowViewModel(
                new PdfiumRenderEngine(),
                settingsFilePath: Path.Combine(dir, "settings.json"));
            var win = new MainWindow { DataContext = vm };

            var bound = win.KeyBindings
                .Select(k => k.Gesture)
                .Where(g => g is not null)
                .ToList();

            KeyGesture[] required =
            [
                new(Key.S, KeyModifiers.Control),
                new(Key.P, KeyModifiers.Control),
                new(Key.F, KeyModifiers.Control),
                new(Key.H, KeyModifiers.Control),
                new(Key.G, KeyModifiers.Control),
                new(Key.Z, KeyModifiers.Control),
                new(Key.Y, KeyModifiers.Control),
                new(Key.W, KeyModifiers.Control),
                new(Key.Tab, KeyModifiers.Control),
                new(Key.F, KeyModifiers.Alt),
                new(Key.Escape)
            ];

            foreach (var req in required)
            {
                Assert.Contains(bound, g => g.Key == req.Key && g.KeyModifiers == req.KeyModifiers);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void PackagingAssets_InstallerWorkflowProfilesAndDictionaries_AreComplete()
    {
        string root = FindRepoRoot();

        // Inno Setup script
        string issPath = Path.Combine(root, "installer", "setup.iss");
        Assert.True(File.Exists(issPath), "Missing installer/setup.iss");
        string iss = File.ReadAllText(issPath);
        Assert.Contains("PrivilegesRequired=lowest", iss);
        Assert.Contains("RegisteredApplications", iss);
        Assert.Contains("OpenWithProgids", iss);
        Assert.Contains("uninsdeletekey", iss);
        foreach (string ext in new[] { ".pdf", ".docx", ".odt", ".rtf", ".xlsx", ".ods", ".csv", ".md" })
        {
            Assert.Contains(ext, iss, StringComparison.OrdinalIgnoreCase);
        }

        // GitHub Actions release workflow
        string wfPath = Path.Combine(root, ".github", "workflows", "release.yml");
        Assert.True(File.Exists(wfPath), "Missing .github/workflows/release.yml");
        string wf = File.ReadAllText(wfPath);
        foreach (string token in new[] { "windows-latest", "dotnet test", "win-x64", "win-arm64", "PublishReadyToRun", "ISCC.exe", "vpk pack", "SHA256", "velopack-win-x64", "velopack-win-arm64" })
        {
            Assert.Contains(token, wf);
        }

        // Publish profiles
        string x64Pub = Path.Combine(root, "src", "PdfStudio.App", "Properties", "PublishProfiles", "win-x64.pubxml");
        string arm64Pub = Path.Combine(root, "src", "PdfStudio.App", "Properties", "PublishProfiles", "win-arm64.pubxml");
        Assert.True(File.Exists(x64Pub));
        Assert.True(File.Exists(arm64Pub));
        Assert.Contains("PublishReadyToRun>true<", File.ReadAllText(x64Pub));
        Assert.Contains("PublishReadyToRun>true<", File.ReadAllText(arm64Pub));

        // Embedded Hunspell dictionaries in PdfStudio.Core
        Assembly coreAsm = typeof(DocumentFormatRegistry).Assembly;
        string[] resources = coreAsm.GetManifestResourceNames();
        Assert.Contains(resources, r => r.EndsWith("en_US.dic", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(resources, r => r.EndsWith("en_US.aff", StringComparison.OrdinalIgnoreCase));

        // VelopackUpdateService reports portable/dev build cleanly on non-installed host
        var updater = new VelopackUpdateService();
        Assert.False(string.IsNullOrWhiteSpace(updater.CurrentVersion));
    }
}
