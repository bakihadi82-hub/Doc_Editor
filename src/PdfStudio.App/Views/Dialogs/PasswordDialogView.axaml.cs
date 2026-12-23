using Avalonia.Controls;
using Avalonia.Input;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Dialogs;

public partial class PasswordDialogView : UserControl
{
    public PasswordDialogView()
    {
        InitializeComponent();
    }

    private void OpenPasswordBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainWindowViewModel vm)
        {
            vm.SubmitOpenPasswordCommand.Execute(null);
            e.Handled = true;
        }
    }
}
