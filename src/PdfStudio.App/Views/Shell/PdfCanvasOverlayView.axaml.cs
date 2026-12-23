using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PdfStudio.App.ViewModels;
using PdfStudio.Core.Forms;

namespace PdfStudio.App.Views.Shell;

public partial class PdfCanvasOverlayView : UserControl
{
    private MainWindowViewModel? _vm;
    private PdfFormField? _editingFormField;

    public PdfCanvasOverlayView()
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
            _vm.RequestFocusInlinePdfTextEdit += FocusInlinePdfTextEditBox;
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
            _vm.RequestFocusInlinePdfTextEdit -= FocusInlinePdfTextEditBox;
            _vm = null;
        }
    }

    public void ShowInlineFormFieldEditor(PdfFormField field, Rect fieldRectDip)
    {
        _editingFormField = field;
        InlineFormEditorHost.Margin = new Thickness(Math.Max(0, fieldRectDip.X), Math.Max(0, fieldRectDip.Y), 0, 0);
        InlineFormEditorHost.Width = Math.Max(80, fieldRectDip.Width);
        InlineFormEditorHost.MinHeight = Math.Max(26, fieldRectDip.Height);
        InlineFormTextBox.Text = field.Value;
        InlineFormEditorHost.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            InlineFormTextBox.Focus();
            InlineFormTextBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void FocusInlinePdfTextEditBox()
    {
        Dispatcher.UIThread.Post(() =>
        {
            InlinePdfTextEditBox.Focus();
            InlinePdfTextEditBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    private void InlinePdfTextEditBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            vm.CommitInlinePdfTextEditCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelInlinePdfTextEditCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void CommitInlineFormEdit()
    {
        if (_editingFormField is not null && DataContext is MainWindowViewModel vm)
        {
            string val = InlineFormTextBox.Text ?? string.Empty;
            if (!string.Equals(_editingFormField.Value, val, StringComparison.Ordinal))
            {
                vm.ToggleOrUpdateFormField(_editingFormField, textValue: val);
            }
        }
        _editingFormField = null;
        InlineFormEditorHost.IsVisible = false;
    }

    private void InlineFormTextBox_OnLostFocus(object? sender, RoutedEventArgs e) => CommitInlineFormEdit();

    private void InlineFormTextBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitInlineFormEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _editingFormField = null;
            InlineFormEditorHost.IsVisible = false;
            e.Handled = true;
        }
    }
}
