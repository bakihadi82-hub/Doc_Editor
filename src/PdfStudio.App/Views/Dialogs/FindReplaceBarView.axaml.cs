using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Dialogs;

public partial class FindReplaceBarView : UserControl
{
    private MainWindowViewModel? _vm;

    public FindReplaceBarView()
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
            _vm.RequestFocusSearchBox += FocusSearchBox;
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
            _vm.RequestFocusSearchBox -= FocusSearchBox;
            _vm = null;
        }
    }

    private void FocusSearchBox()
    {
        Dispatcher.UIThread.Post(() =>
        {
            DocumentSearchBox.Focus();
            DocumentSearchBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void DocumentSearchBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainWindowViewModel vm || !vm.IsSearchBarOpen) return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            vm.PreviousSearchMatchCommand.Execute(null);
        }
        else
        {
            vm.NextSearchMatchCommand.Execute(null);
        }
        e.Handled = true;
    }
}
