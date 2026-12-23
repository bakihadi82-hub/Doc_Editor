using Avalonia.Controls;
using Avalonia.Input;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Dialogs;

public partial class NewTabMenuDialogView : UserControl
{
    public NewTabMenuDialogView()
    {
        InitializeComponent();
    }

    private void NewTabBackdrop_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.IsNewTabMenuOpen = false;
        }
    }
}
