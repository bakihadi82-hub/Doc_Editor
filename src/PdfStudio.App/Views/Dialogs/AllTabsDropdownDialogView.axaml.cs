using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Dialogs;

public partial class AllTabsDropdownDialogView : UserControl
{
    private MainWindowViewModel? _vm;

    public AllTabsDropdownDialogView()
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
            _vm.RequestFocusTabSearchBox += FocusTabSearchInput;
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
            _vm.RequestFocusTabSearchBox -= FocusTabSearchInput;
            _vm = null;
        }
    }

    private void FocusTabSearchInput()
    {
        Dispatcher.UIThread.Post(() =>
        {
            TabSearchInput.Focus();
            TabSearchInput.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void AllTabsBackdrop_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.IsAllTabsDropdownOpen = false;
        }
    }
}
