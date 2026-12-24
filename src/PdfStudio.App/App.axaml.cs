using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using PdfStudio.App.Services;
using PdfStudio.App.ViewModels;
using PdfStudio.App.Views;
using PdfStudio.Core.Editing;
using PdfStudio.Core.Formats;
using PdfStudio.Core.Printing;
using PdfStudio.Core.Rendering;
using PdfStudio.Editing.PdfSharp;
using PdfStudio.Rendering.Pdfium;

namespace PdfStudio.App;

public partial class App : Application
{
    public IServiceProvider? Services { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        Motion.M3Motion.EnableGlobalPopupEntrances();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IPdfRenderEngine, PdfiumRenderEngine>();
        services.AddSingleton<IPdfEditorService, PdfSharpEditorService>();
        services.AddSingleton<IPrintService, WindowsPrintService>();
        services.AddSingleton<IAppUpdateService, VelopackUpdateService>();
        services.AddSingleton<IDocumentFormatRegistry>(_ => DocumentFormatRegistration.CreateDefaultRegistry());
        services.AddSingleton<MainWindowViewModel>();
        Services = services.BuildServiceProvider();

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            if (Services?.GetService<MainWindowViewModel>() is { } vm)
            {
                vm.ShowExceptionDialog(e.Exception, "Dispatcher.UIThread.UnhandledException");
                e.Handled = true;
            }
            else
            {
                CrashLogger.LogException(e.Exception, "Dispatcher.UIThread.UnhandledException");
            }
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = Services.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow
            {
                DataContext = vm
            };

            desktop.MainWindow = window;
            vm.CheckForRecoverableDrafts();
            vm.StartAutoSaveTimer();
            vm.StartBackgroundUpdateCheck();
            desktop.Exit += async (_, _) =>
            {
                try
                {
                    if (Services is IAsyncDisposable asyncDisposable)
                    {
                        await asyncDisposable.DisposeAsync();
                    }
                }
                catch (Exception ex)
                {
                    CrashLogger.LogException(ex, "App.Exit.Dispose");
                }
            };

            if (desktop.Args is { Length: > 0 })
            {
                var startupPaths = desktop.Args
                    .Where(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith('-'))
                    .Select(Path.GetFullPath)
                    .Where(File.Exists)
                    .ToList();

                if (startupPaths.Count > 0)
                {
                    _ = OpenStartupFilesAsync(vm, startupPaths);
                }
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task OpenStartupFilesAsync(MainWindowViewModel vm, IReadOnlyList<string> paths)
    {
        foreach (string path in paths)
        {
            try
            {
                await vm.LoadFileAsync(path);
            }
            catch (Exception ex)
            {
                CrashLogger.LogException(ex, $"App.OpenStartupFilesAsync({path})");
            }
        }
    }

    public static void HandleExternalLaunchMessage(string message)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                if (Current is not App app) return;

                if (app.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
                {
                    if (window.WindowState == WindowState.Minimized)
                    {
                        window.WindowState = WindowState.Normal;
                    }
                    window.Activate();
                    window.Topmost = true;
                    window.Topmost = false;
                }

                if (!string.Equals(message, SingleInstanceCoordinator.ActivateCommand, StringComparison.Ordinal) &&
                    !string.IsNullOrWhiteSpace(message))
                {
                    string fullPath = Path.GetFullPath(message);
                    if (File.Exists(fullPath) &&
                        app.Services?.GetService<MainWindowViewModel>() is { } vm)
                    {
                        await vm.LoadFileAsync(fullPath);
                    }
                }
            }
            catch (Exception ex)
            {
                CrashLogger.LogException(ex, "App.HandleExternalLaunchMessage");
            }
        });
    }
}

