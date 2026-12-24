using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PdfStudio.App.Motion;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Shell;

public partial class BackstageView : UserControl
{
    private MainWindowViewModel? _vm;
    private int _lastPageIndex;

    public BackstageView()
    {
        InitializeComponent();
        BackstageNavItemsGrid.SizeChanged += OnNavLayoutChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        Unsubscribe();
        base.OnDataContextChanged(e);
        _vm = DataContext as MainWindowViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _lastPageIndex = (int)_vm.ActiveBackstagePage;
            QueueIndicatorSync(animate: false);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.PropertyChanged += OnVmPropertyChanged;
        }
        QueueIndicatorSync(animate: false);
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
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm = null;
        }
    }

    private void OnNavLayoutChanged(object? sender, SizeChangedEventArgs e)
    {
        SyncActiveIndicator(animate: false);
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;

        if (e.PropertyName == nameof(MainWindowViewModel.ActiveBackstagePage))
        {
            int nextIdx = (int)_vm.ActiveBackstagePage;
            int direction = nextIdx >= _lastPageIndex ? 1 : -1;
            _lastPageIndex = nextIdx;

            SyncActiveIndicator(animate: _vm.IsBackstageOpen);
            QueueIndicatorSync(animate: _vm.IsBackstageOpen);
            if (_vm.IsBackstageOpen)
            {
                M3Motion.PlayDirectionalSlide(BackstageContentHost, direction, distancePx: 18.0, vertical: true);
            }
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsBackstageOpen) && _vm.IsBackstageOpen)
        {
            SyncActiveIndicator(animate: false);
            QueueIndicatorSync(animate: false);
        }
    }

    private void QueueIndicatorSync(bool animate)
    {
        Dispatcher.UIThread.Post(() => SyncActiveIndicator(animate), DispatcherPriority.Loaded);
    }

    private void SyncActiveIndicator(bool animate)
    {
        if (_vm is null)
        {
            ActiveBackstageIndicator.Opacity = 0;
            return;
        }

        string activeParam = _vm.ActiveBackstagePage.ToString();
        Button? target = FindActiveButton(BackstageTopNavPanel, activeParam)
                         ?? FindActiveButton(BackstageBottomNavPanel, activeParam);

        M3Motion.UpdateVerticalIndicator(BackstageNavHost, ActiveBackstageIndicator, target, animate: animate);
    }

    private static Button? FindActiveButton(Panel panel, string activeParam)
    {
        foreach (var child in panel.Children)
        {
            if (child is Button btn &&
                btn.Classes.Contains("backstage-nav-btn") &&
                string.Equals(btn.CommandParameter as string, activeParam, StringComparison.OrdinalIgnoreCase))
            {
                return btn;
            }
        }
        return null;
    }
}
