using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using PdfStudio.App.Motion;
using PdfStudio.App.ViewModels;

namespace PdfStudio.App.Views.Shell;

public partial class NavigationPaneView : UserControl
{
    private MainWindowViewModel? _vm;
    private PageThumbnailViewModel? _dragSourceThumb;
    private Point _dragStartPoint;
    private bool _isDraggingThumbnail;
    private int _dragTargetIndex = -1;
    private int _lastNavTabIndex;

    public NavigationPaneView()
    {
        InitializeComponent();
        CollapsedRailDestPanel.SizeChanged += (_, _) => SyncCollapsedRailIndicator(animate: false);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        Unsubscribe();
        base.OnDataContextChanged(e);
        _vm = DataContext as MainWindowViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.RequestUpdateThumbnailViewport += OnRequestUpdateThumbnailViewport;
            _lastNavTabIndex = (int)_vm.ActiveNavigationTab;
            QueueRailIndicatorSync(animate: false);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.RequestUpdateThumbnailViewport -= OnRequestUpdateThumbnailViewport;
            _vm.RequestUpdateThumbnailViewport += OnRequestUpdateThumbnailViewport;
        }
        QueueRailIndicatorSync(animate: false);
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
            _vm.RequestUpdateThumbnailViewport -= OnRequestUpdateThumbnailViewport;
            _vm = null;
        }
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        if (e.PropertyName == nameof(MainWindowViewModel.ActiveNavigationTab))
        {
            int nextIdx = (int)_vm.ActiveNavigationTab;
            int direction = nextIdx >= _lastNavTabIndex ? 1 : -1;
            _lastNavTabIndex = nextIdx;

            SyncCollapsedRailIndicator(animate: true);
            QueueRailIndicatorSync(animate: true);
            if (_vm.IsLeftNavVisible)
            {
                M3Motion.PlayDirectionalSlide(NavPaneContentStack, direction, distancePx: 14.0, vertical: false);
            }
        }
        else if (e.PropertyName is nameof(MainWindowViewModel.IsLeftPanelOpen)
                 or nameof(MainWindowViewModel.IsLeftRailCollapsed)
                 or nameof(MainWindowViewModel.IsPdfWorkspaceActive))
        {
            SyncCollapsedRailIndicator(animate: false);
            QueueRailIndicatorSync(animate: false);
        }
    }

    private void QueueRailIndicatorSync(bool animate)
    {
        Dispatcher.UIThread.Post(() => SyncCollapsedRailIndicator(animate), DispatcherPriority.Loaded);
    }

    private void SyncCollapsedRailIndicator(bool animate)
    {
        if (_vm is null)
        {
            ActiveCollapsedRailIndicator.Opacity = 0;
            return;
        }

        string activeParam = _vm.ActiveNavigationTab.ToString();
        Button? target = null;
        foreach (var child in CollapsedRailDestPanel.Children)
        {
            if (child is Button btn &&
                btn.Classes.Contains("rail-dest") &&
                btn.IsVisible &&
                string.Equals(btn.CommandParameter as string, activeParam, StringComparison.OrdinalIgnoreCase))
            {
                target = btn;
                break;
            }
        }

        M3Motion.UpdateVerticalIndicator(CollapsedRailDestHost, ActiveCollapsedRailIndicator, target, animate: animate);
    }

    private void OnRequestUpdateThumbnailViewport()
        => Dispatcher.UIThread.Post(UpdateVisibleThumbnailsInViewport, DispatcherPriority.Background);

    private void ThumbnailCard_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control ctrl && ctrl.DataContext is PageThumbnailViewModel thumb &&
            e.GetCurrentPoint(ctrl).Properties.IsLeftButtonPressed)
        {
            _dragSourceThumb = thumb;
            _dragStartPoint = e.GetPosition(ThumbnailItemsControl);
            _isDraggingThumbnail = false;
            _dragTargetIndex = -1;
            e.Pointer.Capture(ctrl);
        }
    }

    private void ThumbnailCard_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragSourceThumb is null || DataContext is not MainWindowViewModel vm) return;

        var pos = e.GetPosition(ThumbnailItemsControl);
        if (!_isDraggingThumbnail)
        {
            var delta = pos - _dragStartPoint;
            if (Math.Abs(delta.X) + Math.Abs(delta.Y) < 6.0) return;
            _isDraggingThumbnail = true;
        }

        UpdateDropIndicator(vm, pos);
    }

    private void ThumbnailCard_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is Control ctrl && e.Pointer.Captured == ctrl)
        {
            e.Pointer.Capture(null);
        }

        if (_dragSourceThumb is null || DataContext is not MainWindowViewModel vm)
        {
            ClearDropIndicators(DataContext as MainWindowViewModel);
            _dragSourceThumb = null;
            _isDraggingThumbnail = false;
            _dragTargetIndex = -1;
            return;
        }

        var source = _dragSourceThumb;
        bool wasDragging = _isDraggingThumbnail;
        int targetIdx = _dragTargetIndex;

        ClearDropIndicators(vm);
        _dragSourceThumb = null;
        _isDraggingThumbnail = false;
        _dragTargetIndex = -1;

        if (!wasDragging)
        {
            vm.SelectThumbnailCommand.Execute(source);
        }
        else if (targetIdx >= 0 && targetIdx != source.DisplayIndex)
        {
            vm.MovePage(source.DisplayIndex, targetIdx);
        }
    }

    private void UpdateDropIndicator(MainWindowViewModel vm, Point posInItemsControl)
    {
        ClearDropIndicators(vm);
        if (_dragSourceThumb is null || vm.PageThumbnails.Count == 0) return;

        int sourceIdx = _dragSourceThumb.DisplayIndex;
        int bestTarget = sourceIdx;
        double bestDist = double.MaxValue;
        bool insertAfter = false;

        foreach (var thumb in vm.PageThumbnails)
        {
            var container = ThumbnailItemsControl.ContainerFromIndex(thumb.DisplayIndex);
            if (container is null) continue;

            var topLeft = container.TranslatePoint(new Point(0, 0), ThumbnailItemsControl);
            if (topLeft is null) continue;

            double top = topLeft.Value.Y;
            double mid = top + container.Bounds.Height * 0.5;
            double dist = Math.Abs(posInItemsControl.Y - mid);

            if (dist < bestDist)
            {
                bestDist = dist;
                insertAfter = posInItemsControl.Y > mid;
                bestTarget = thumb.DisplayIndex;
            }
        }

        int finalIndex = bestTarget;
        if (insertAfter && bestTarget < sourceIdx) finalIndex = bestTarget + 1;
        else if (!insertAfter && bestTarget > sourceIdx) finalIndex = bestTarget - 1;

        _dragTargetIndex = Math.Clamp(finalIndex, 0, vm.PageThumbnails.Count - 1);
        if (_dragTargetIndex != sourceIdx)
        {
            if (insertAfter) vm.PageThumbnails[bestTarget].IsDropTargetAfter = true;
            else vm.PageThumbnails[bestTarget].IsDropTargetBefore = true;
        }
    }

    private static void ClearDropIndicators(MainWindowViewModel? vm)
    {
        if (vm is null) return;
        foreach (var item in vm.PageThumbnails)
        {
            item.IsDropTargetBefore = false;
            item.IsDropTargetAfter = false;
        }
    }

    private void ThumbnailScrollViewer_OnScrollChanged(object? sender, ScrollChangedEventArgs e)
        => UpdateVisibleThumbnailsInViewport();

    private void ThumbnailScrollViewer_OnSizeChanged(object? sender, SizeChangedEventArgs e)
        => UpdateVisibleThumbnailsInViewport();

    private void UpdateVisibleThumbnailsInViewport()
    {
        if (DataContext is not MainWindowViewModel vm ||
            !vm.HasOpenDocument ||
            !vm.IsPagesTabActive ||
            vm.PageThumbnails.Count == 0)
        {
            return;
        }

        double viewportH = ThumbnailScrollViewer.Viewport.Height;
        if (viewportH <= 0) return;

        int firstVisible = -1;
        int lastVisible = -1;
        var itemsOrigin = ThumbnailItemsControl.TranslatePoint(new Point(0, 0), ThumbnailScrollViewer);
        if (itemsOrigin is { } origin)
        {
            for (int i = 0; i < vm.PageThumbnails.Count; i++)
            {
                var container = ThumbnailItemsControl.ContainerFromIndex(i);
                if (container is null || container.Bounds.Height <= 0) continue;

                double top = origin.Y + container.Bounds.Top;
                double bottom = origin.Y + container.Bounds.Bottom;
                if (bottom >= 0 && top <= viewportH)
                {
                    if (firstVisible < 0) firstVisible = i;
                    lastVisible = i;
                }
                else if (firstVisible >= 0 && top > viewportH)
                {
                    break;
                }
            }
        }

        if (firstVisible < 0)
        {
            const double estimatedItemHeight = 168.0;
            double offsetY = Math.Max(0, ThumbnailScrollViewer.Offset.Y);
            firstVisible = Math.Clamp((int)Math.Floor(offsetY / estimatedItemHeight), 0, vm.PageThumbnails.Count - 1);
            lastVisible = Math.Clamp((int)Math.Floor((offsetY + viewportH) / estimatedItemHeight), firstVisible, vm.PageThumbnails.Count - 1);
        }

        vm.UpdateThumbnailViewport(firstVisible, lastVisible);
    }
}
