using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace PdfStudio.App.Views.Shell;

public partial class TitleBarView : UserControl
{
    public TitleBarView()
    {
        InitializeComponent();
    }

    private static bool IsDraggableTitleBarSource(object? source) =>
        source is Border or Grid or TextBlock or StackPanel or ScrollContentPresenter;

    private void TitleBar_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed &&
            IsDraggableTitleBarSource(e.Source) &&
            TopLevel.GetTopLevel(this) is Window window)
        {
            window.BeginMoveDrag(e);
        }
    }

    private void TitleBar_OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (IsDraggableTitleBarSource(e.Source))
        {
            ToggleMaximize();
        }
    }

    private void MinimizeButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.WindowState = WindowState.Minimized;
        }
    }

    private void MaximizeButton_OnClick(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.Close();
        }
    }

    private void ToggleMaximize()
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.WindowState = window.WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }
    }
}
