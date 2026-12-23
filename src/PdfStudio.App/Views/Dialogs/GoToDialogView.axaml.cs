using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Dialogs;

public partial class GoToDialogView : UserControl
{
    private MainWindowViewModel? _vm;

    public GoToDialogView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        Unsubscribe();
        base.OnDataContextChanged(e);
        if (DataContext is MainWindowViewModel vm)
        {
            _vm = vm;
            _vm.RequestFocusPageJumpBox += FocusInputBox;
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
            _vm.RequestFocusPageJumpBox -= FocusInputBox;
            _vm = null;
        }
    }

    private void FocusInputBox()
    {
        Dispatcher.UIThread.Post(() =>
        {
            GoToInputBox.Focus();
            GoToInputBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void GoToInputBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (e.Key == Key.Enter)
        {
            vm.CommitPageJumpCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelPageJumpCommand.Execute(null);
            e.Handled = true;
        }
    }
}
