using Avalonia.Controls;
using Avalonia.Input;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Dialogs;

public partial class CommandPaletteDialogView : UserControl
{
    public CommandPaletteDialogView()
    {
        InitializeComponent();
    }

    public void FocusSearchBox() => CommandSearchBox.Focus();

    private void ModalBackdrop_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.CloseCommandPaletteCommand.Execute(null);
        }
    }
}
