using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Shell;

public partial class StatusBarView : UserControl
{
    private MainWindowViewModel? _vm;

    public event Action? RequestFocusCanvas;

    public StatusBarView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        Unsubscribe();
        base.OnDataContextChanged(e);
        _vm = DataContext as MainWindowViewModel;
        if (_vm is not null)
        {
            _vm.RequestFocusPageJumpBox += FocusPageJumpBox;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Unsubscribe();
        base.OnDetachedFromVisualTree(e);
    }

    private void Unsubscribe()
    {
        if (_vm is not null)
        {
            _vm.RequestFocusPageJumpBox -= FocusPageJumpBox;
            _vm = null;
        }
    }

    private void FocusPageJumpBox()
    {
        Dispatcher.UIThread.Post(() =>
        {
            PageJumpTextBox.Focus();
            PageJumpTextBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void PageJumpTextBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (e.Key == Key.Enter)
        {
            vm.CommitPageJumpCommand.Execute(null);
            RequestFocusCanvas?.Invoke();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelPageJumpCommand.Execute(null);
            RequestFocusCanvas?.Invoke();
            e.Handled = true;
        }
    }

    private void PageJumpTextBox_OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm && vm.IsPageJumpEditing)
        {
            vm.CancelPageJumpCommand.Execute(null);
        }
    }
}
