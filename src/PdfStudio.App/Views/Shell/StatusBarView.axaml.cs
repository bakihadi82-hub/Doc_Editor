using Avalonia.Controls;

namespace PdfStudio.App.Views.Shell;

public partial class StatusBarView : UserControl
{
    public event Action? RequestFocusCanvas;

    public StatusBarView()
    {
        InitializeComponent();
    }

    public void FocusCanvas() => RequestFocusCanvas?.Invoke();
}
