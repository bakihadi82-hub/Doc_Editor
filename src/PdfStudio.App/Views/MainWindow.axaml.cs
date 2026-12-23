using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PdfStudio.App.Services;
using PdfStudio.App.ViewModels;
using PdfStudio.Core.Formats;

namespace PdfStudio.App.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _vm;
    private bool _confirmedAppExit;

    public MainWindow()
    {
        InitializeComponent();

        AddHandler(DragDrop.DropEvent, OnFileDrop, RoutingStrategies.Bubble | RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, OnFileDragOver, RoutingStrategies.Bubble | RoutingStrategies.Tunnel, handledEventsToo: true);

        PdfCanvas.RequestEditFormField += PdfOverlayView.ShowInlineFormFieldEditor;
        StatusBar.RequestFocusCanvas += () => PdfCanvas.Focus();
        Deactivated += (_, _) => PdfCanvas.SetSpacebarHeld(false);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        UnsubscribeViewModel();
        base.OnDataContextChanged(e);

        if (DataContext is MainWindowViewModel vm)
        {
            _vm = vm;
            vm.PromptOnDirtyTabClose = true;
            vm.RequestOpenFilePath += PickSupportedFileAsync;
            vm.RequestOpenFilePaths += PickSupportedFilesAsync;
            vm.RequestOpenMultipleFilePaths += PickMultiplePdfFilesAsync;
            vm.RequestSaveFilePath += PickSaveDocumentFileAsync;
            vm.RequestImportPngBytes += PickPngBytesAsync;
            vm.RequestInsertImageFile += PickInsertImageFileAsync;
            vm.RequestCopyToClipboard += CopyTextToClipboardAsync;
            vm.RequestConfirmedWindowClose += OnConfirmedWindowClose;
            vm.PropertyChanged += OnViewModelPropertyChanged;
            SyncLeftNavColumnWidth();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        UnsubscribeViewModel();
        base.OnClosed(e);
    }

    private void UnsubscribeViewModel()
    {
        if (_vm is null) return;
        _vm.RequestOpenFilePath -= PickSupportedFileAsync;
        _vm.RequestOpenFilePaths -= PickSupportedFilesAsync;
        _vm.RequestOpenMultipleFilePaths -= PickMultiplePdfFilesAsync;
        _vm.RequestSaveFilePath -= PickSaveDocumentFileAsync;
        _vm.RequestImportPngBytes -= PickPngBytesAsync;
        _vm.RequestInsertImageFile -= PickInsertImageFileAsync;
        _vm.RequestCopyToClipboard -= CopyTextToClipboardAsync;
        _vm.RequestConfirmedWindowClose -= OnConfirmedWindowClose;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm = null;
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.HasOpenDocument)
            or nameof(MainWindowViewModel.IsLeftPanelOpen)
            or nameof(MainWindowViewModel.IsLeftNavVisible)
            or nameof(MainWindowViewModel.IsLeftRailCollapsed)
            or nameof(MainWindowViewModel.LeftSidebarWidth))
        {
            SyncLeftNavColumnWidth();
        }
    }

    private void SyncLeftNavColumnWidth()
    {
        if (WorkspaceGrid.ColumnDefinitions.Count == 0) return;
        var col = WorkspaceGrid.ColumnDefinitions[0];
        if (_vm is null || !_vm.HasOpenDocument)
        {
            col.MinWidth = 0;
            col.MaxWidth = 0;
            col.Width = new GridLength(0);
        }
        else if (!_vm.IsLeftPanelOpen)
        {
            col.MinWidth = 56;
            col.MaxWidth = 56;
            col.Width = new GridLength(56);
        }
        else
        {
            double width = Math.Clamp(_vm.LeftSidebarWidth, 200, 360);
            col.MinWidth = 200;
            col.MaxWidth = 360;
            col.Width = new GridLength(width);
        }
    }

    private void LeftNavSplitter_OnDragCompleted(object? sender, VectorEventArgs e)
    {
        if (_vm is null || !_vm.IsLeftPanelOpen || WorkspaceGrid.ColumnDefinitions.Count == 0) return;
        double actual = WorkspaceGrid.ColumnDefinitions[0].ActualWidth;
        if (actual >= 180)
        {
            _vm.LeftSidebarWidth = Math.Clamp(actual, 200, 360);
        }
    }

    private void OnConfirmedWindowClose()
    {
        _confirmedAppExit = true;
        Close();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is not MainWindowViewModel vm) return;

        if (vm.WindowLeft is int left && vm.WindowTop is int top && Screens is not null)
        {
            var workingAreas = Screens.All.Select(s => s.WorkingArea).ToList();
            if (workingAreas.Count > 0)
            {
                var desired = new PixelRect(
                    left,
                    top,
                    Math.Max((int)MinWidth, (int)Math.Round(vm.WindowWidth)),
                    Math.Max((int)MinHeight, (int)Math.Round(vm.WindowHeight)));
                var clamped = WindowBoundsHelper.ValidateAndClampBounds(
                    desired,
                    workingAreas,
                    new PixelSize((int)MinWidth, (int)MinHeight));
                Position = clamped.Position;
                Width = clamped.Width;
                Height = clamped.Height;
            }
        }

        if (vm.IsWindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            if (!_confirmedAppExit && vm.TryPromptAppExit())
            {
                e.Cancel = true;
                return;
            }

            vm.IsWindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                vm.WindowLeft = Position.X;
                vm.WindowTop = Position.Y;
                vm.WindowWidth = Width;
                vm.WindowHeight = Height;
            }
            vm.SaveSettingsSnapshot();
        }
        base.OnClosing(e);
    }

    private async Task CopyTextToClipboardAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not MainWindowViewModel vm) return;

        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (ctrl && e.Key == Key.K)
        {
            vm.ToggleCommandPaletteCommand.Execute(null);
            if (vm.IsCommandPaletteOpen)
            {
                CommandPaletteDialog.FocusSearchBox();
            }
            e.Handled = true;
            return;
        }

        bool isTextBoxFocused = e.Source is TextBox || FocusManager?.GetFocusedElement() is TextBox || FocusManager?.GetFocusedElement() is Controls.RichText.RichDocumentCanvasControl;
        if (ctrl && e.Key == Key.C && !isTextBoxFocused &&
            vm.IsPdfWorkspaceActive && vm.IsPdfSelectionPillVisible && !string.IsNullOrEmpty(vm.SelectedPdfText))
        {
            vm.CopySelectedPdfTextCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (isTextBoxFocused || !vm.IsPdfWorkspaceActive) return;

        switch (e.Key)
        {
            case Key.PageDown:
                vm.PageDownViewportCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.PageUp:
                vm.PageUpViewportCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Space:
                if (shift) vm.PageUpViewportCommand.Execute(null);
                else PdfCanvas.SetSpacebarHeld(true);
                e.Handled = true;
                break;
            case Key.Home:
                vm.FirstPageCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.End:
                vm.LastPageCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Delete:
                if (vm.SelectedAnnotation is not null) vm.DeleteSelectedAnnotationCommand.Execute(null);
                else vm.DeleteSelectedPageCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.OemOpenBrackets:
                vm.ToggleLeftPanelCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.OemCloseBrackets:
                vm.ToggleRightPanelCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.V:
                vm.SetSelectToolCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.H:
                vm.SetHandToolCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.E:
                vm.SetEditTextToolCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.U:
                vm.SetHighlightToolCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.P:
                vm.SetDrawToolCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.T:
                vm.SetTextToolCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.N:
                vm.SetNoteToolCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.R:
                vm.SetRedactToolCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Space) PdfCanvas.SetSpacebarHeld(false);
    }

    private async Task<string?> PickSupportedFileAsync()
    {
        var paths = await PickSupportedFilesAsync();
        return paths?.FirstOrDefault();
    }

    private async Task<IReadOnlyList<string>?> PickSupportedFilesAsync()
    {
        var registry = (DataContext as MainWindowViewModel)?.FormatRegistry ?? DocumentFormatRegistry.Default;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Document(s)",
            AllowMultiple = true,
            FileTypeFilter = DocumentFormatRegistration.BuildOpenFilePickerFilters(registry)
        });

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();

        return paths.Count > 0 ? paths : null;
    }

    private async Task<IReadOnlyList<string>?> PickMultiplePdfFilesAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Merge PDFs",
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("PDF Files") { Patterns = ["*.pdf"] }]
        });

        var paths = files
            .Select(f => f.TryGetLocalPath())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToList();

        return paths.Count > 0 ? paths : null;
    }

    private async Task<string?> PickSaveDocumentFileAsync(string suggestedFileName)
    {
        string ext = Path.GetExtension(suggestedFileName).TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(ext)) ext = "pdf";

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Document",
            SuggestedFileName = suggestedFileName,
            DefaultExtension = ext,
            FileTypeChoices =
            [
                new FilePickerFileType($"{ext.ToUpperInvariant()} File") { Patterns = [$"*.{ext}"] },
                new FilePickerFileType("All Files") { Patterns = ["*.*"] }
            ]
        });

        return file?.TryGetLocalPath();
    }

    private async Task<byte[]?> PickPngBytesAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Signature",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("PNG Images") { Patterns = ["*.png"] }]
        });

        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        return await File.ReadAllBytesAsync(path);
    }

    private async Task<(byte[] Bytes, string MimeType, string FileName)?> PickInsertImageFileAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Insert Picture",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.webp"] }]
        });

        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        string mime = ext switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".bmp" => "image/bmp",
            ".webp" => "image/webp",
            _ => "image/png"
        };
        return (await File.ReadAllBytesAsync(path), mime, Path.GetFileName(path));
    }

    private void OnFileDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
        }
    }

    private async void OnFileDrop(object? sender, DragEventArgs e)
    {
        var vm = DataContext as MainWindowViewModel;
        try
        {
            if (vm is null) return;
            var files = e.DataTransfer.TryGetFiles();
            if (files is null) return;

            foreach (var file in files)
            {
                string? path = file.TryGetLocalPath();
                if (!string.IsNullOrWhiteSpace(path) && vm.FormatRegistry.IsSupportedFile(path))
                {
                    e.Handled = true;
                    await vm.LoadFileAsync(path);
                }
            }
        }
        catch (Exception ex)
        {
            if (vm is not null)
            {
                var formatted = vm.ShowExceptionDialog(ex, "MainWindow.OnFileDrop");
                vm.StatusMessage = formatted.Title;
            }
            else
            {
                CrashLogger.LogException(ex, "MainWindow.OnFileDrop");
            }
        }
    }

    private void Canvas_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && !vm.HasOpenDocument && sender is Control ctrl)
        {
            var pt = e.GetPosition(ctrl);
            double scale = vm.ZoomPercent / 100.0;
            vm.CursorXPt = Math.Round(pt.X * 72.0 / (96.0 * scale), 1);
            vm.CursorYPt = Math.Round(pt.Y * 72.0 / (96.0 * scale), 1);
        }
    }
}
