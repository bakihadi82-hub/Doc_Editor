using Avalonia.Controls;
using Avalonia.Input;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Dialogs;

public partial class ThemePickerDialogView : UserControl
{
    public ThemePickerDialogView()
    {
        InitializeComponent();
    }

    private void ThemePickerBackdrop_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.CloseThemePickerCommand.Execute(null);
        }
    }
}
