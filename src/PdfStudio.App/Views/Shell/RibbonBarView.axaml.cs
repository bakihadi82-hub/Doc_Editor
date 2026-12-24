using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using PdfStudio.App.Motion;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Shell;

public partial class RibbonBarView : UserControl
{
    private MainWindowViewModel? _vm;
    private int _lastTabIndex;

    public RibbonBarView()
    {
        InitializeComponent();
        RibbonTabsPanel.SizeChanged += OnTabsLayoutChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        Unsubscribe();
        base.OnDataContextChanged(e);
        _vm = DataContext as MainWindowViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _lastTabIndex = (int)_vm.SelectedRibbonTab;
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

    private void OnTabsLayoutChanged(object? sender, SizeChangedEventArgs e)
    {
        SyncActiveTabIndicator(animate: false);
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;

        if (e.PropertyName == nameof(MainWindowViewModel.SelectedRibbonTab))
        {
            int nextIdx = (int)_vm.SelectedRibbonTab;
            int direction = nextIdx >= _lastTabIndex ? 1 : -1;
            _lastTabIndex = nextIdx;

            SyncActiveTabIndicator(animate: true);
            QueueIndicatorSync(animate: true);
            if (_vm.ShowExpandedRibbonBand)
            {
                M3Motion.PlayDirectionalSlide(ExpandedRibbonContentHost, direction, distancePx: 16.0, vertical: false);
            }
        }
        else if (e.PropertyName is nameof(MainWindowViewModel.HasOpenDocument)
                 or nameof(MainWindowViewModel.ActiveTab)
                 or nameof(MainWindowViewModel.IsRibbonMode))
        {
            SyncActiveTabIndicator(animate: false);
            QueueIndicatorSync(animate: false);
        }
    }

    private void QueueIndicatorSync(bool animate)
    {
        Dispatcher.UIThread.Post(() => SyncActiveTabIndicator(animate), DispatcherPriority.Loaded);
    }

    private void SyncActiveTabIndicator(bool animate)
    {
        if (_vm is null)
        {
            ActiveRibbonTabIndicator.Opacity = 0;
            return;
        }

        string activeParam = _vm.SelectedRibbonTab.ToString();
        Button? target = null;
        foreach (var child in RibbonTabsPanel.Children)
        {
            if (child is Button btn &&
                btn.Classes.Contains("ribbon-tab") &&
                !btn.Classes.Contains("contextual") &&
                btn.IsVisible &&
                string.Equals(btn.CommandParameter as string, activeParam, StringComparison.OrdinalIgnoreCase))
            {
                target = btn;
                break;
            }
        }

        M3Motion.UpdateHorizontalIndicator(RibbonTabStripHost, ActiveRibbonTabIndicator, target, horizontalInset: 10.0, animate: animate);
    }
}
