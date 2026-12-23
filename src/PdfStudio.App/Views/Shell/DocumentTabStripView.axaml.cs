using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Shell;

public partial class DocumentTabStripView : UserControl
{
    private MainWindowViewModel? _vm;
    private DocumentTabViewModel? _dragSourceTab;
    private Point _tabDragStartPoint;
    private bool _isDraggingTab;

    public DocumentTabStripView()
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
            _vm.OpenTabs.CollectionChanged += OnOpenTabsCollectionChanged;
            Dispatcher.UIThread.Post(UpdateTabStripLayout, DispatcherPriority.Background);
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
            _vm.OpenTabs.CollectionChanged -= OnOpenTabsCollectionChanged;
            _vm = null;
        }
    }

    private void OnOpenTabsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => Dispatcher.UIThread.Post(UpdateTabStripLayout, DispatcherPriority.Background);

    private void TabStripScroll_OnSizeChanged(object? sender, SizeChangedEventArgs e)
        => UpdateTabStripLayout();

    private void UpdateTabStripLayout()
    {
        if (DataContext is not MainWindowViewModel vm) return;

        int totalTabs = vm.OpenTabs.Count;
        if (totalTabs == 0)
        {
            TabScrollLeftBtn.IsVisible = false;
            TabScrollRightBtn.IsVisible = false;
            return;
        }

        double availWidth = TabStripScroll.Bounds.Width;
        if (availWidth <= 0) availWidth = Math.Max(400, Bounds.Width - 120);

        int pinnedCount = vm.OpenTabs.Count(t => t.IsPinned);
        int unpinnedCount = totalTabs - pinnedCount;
        const double pinnedWidth = 136;
        double spacing = Math.Max(0, totalTabs - 1) * 3.0;
        double remainingForUnpinned = Math.Max(0, availWidth - pinnedCount * pinnedWidth - spacing - 4);
        double unpinnedWidth = unpinnedCount > 0
            ? Math.Clamp(remainingForUnpinned / unpinnedCount, 120.0, 230.0)
            : 210.0;

        double totalRequired = pinnedCount * pinnedWidth + unpinnedCount * unpinnedWidth + spacing;
        foreach (var tab in vm.OpenTabs)
        {
            tab.TabPillWidth = tab.IsPinned ? pinnedWidth : unpinnedWidth;
        }

        bool overflow = totalRequired > availWidth + 1.0;
        TabScrollLeftBtn.IsVisible = overflow;
        TabScrollRightBtn.IsVisible = overflow;
    }

    private void TabScrollLeft_OnClick(object? sender, RoutedEventArgs e)
        => TabStripScroll.Offset = new Vector(Math.Max(0, TabStripScroll.Offset.X - 180), TabStripScroll.Offset.Y);

    private void TabScrollRight_OnClick(object? sender, RoutedEventArgs e)
        => TabStripScroll.Offset = new Vector(TabStripScroll.Offset.X + 180, TabStripScroll.Offset.Y);

    private void BrowserTab_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (sender is not Control ctrl || ctrl.DataContext is not DocumentTabViewModel tab) return;

        var props = e.GetCurrentPoint(ctrl).Properties;
        if (props.IsMiddleButtonPressed)
        {
            vm.CloseTabCommand.Execute(tab);
            e.Handled = true;
            return;
        }

        if (props.IsLeftButtonPressed)
        {
            _dragSourceTab = tab;
            _tabDragStartPoint = e.GetPosition(BrowserTabItemsControl);
            _isDraggingTab = false;
            e.Pointer.Capture(BrowserTabItemsControl);
            if (!ReferenceEquals(vm.ActiveTab, tab))
            {
                vm.SwitchTabCommand.Execute(tab);
            }
            e.Handled = true;
        }
    }

    private void BrowserTabItemsControl_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragSourceTab is null || DataContext is not MainWindowViewModel vm) return;
        var pos = e.GetPosition(BrowserTabItemsControl);
        if (!_isDraggingTab)
        {
            if (Math.Abs(pos.X - _tabDragStartPoint.X) < 10.0) return;
            _isDraggingTab = true;
        }

        int sourceIdx = vm.OpenTabs.IndexOf(_dragSourceTab);
        if (sourceIdx < 0) return;

        for (int i = 0; i < vm.OpenTabs.Count; i++)
        {
            var container = BrowserTabItemsControl.ContainerFromIndex(i);
            if (container is null) continue;
            var tl = container.TranslatePoint(new Point(0, 0), BrowserTabItemsControl);
            if (tl is null) continue;
            if (pos.X >= tl.Value.X && pos.X <= tl.Value.X + container.Bounds.Width)
            {
                if (i != sourceIdx)
                {
                    vm.MoveTab(sourceIdx, i);
                }
                break;
            }
        }
    }

    private void BrowserTabItemsControl_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragSourceTab is not null)
        {
            if (e.Pointer.Captured == BrowserTabItemsControl)
            {
                e.Pointer.Capture(null);
            }
            _dragSourceTab = null;
            _isDraggingTab = false;
        }
    }
}
