using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.TextInput;
using Avalonia.Threading;
using PdfStudio.App.ViewModels;
using PdfStudio.Core.Documents.Flow;

namespace PdfStudio.App.Controls.RichText;

/// <summary>
/// Real paginated word-processing canvas rendered with Avalonia TextLayout / HarfBuzz / Skia.
/// Supports cross-paragraph/page selection, IME input, Hunspell wavy underlines, and rich clipboard.
/// </summary>
public sealed partial class RichDocumentCanvasControl : Control
{
    public static readonly StyledProperty<RichDocWorkspaceViewModel?> WorkspaceProperty =
        AvaloniaProperty.Register<RichDocumentCanvasControl, RichDocWorkspaceViewModel?>(nameof(Workspace));

    public RichDocWorkspaceViewModel? Workspace
    {
        get => GetValue(WorkspaceProperty);
        set => SetValue(WorkspaceProperty, value);
    }

    private FlowLayoutDocument? _layout;
    private FlowLayoutCache _layoutCache = new();
    private int _builtDocVersion = -1;
    private int _builtZoom = -1;
    private double _builtWidth = -1;
    private double _viewportWidth;
    private double _viewportTop;
    private double _viewportHeight;
    private bool _metricsNotifyPending;
    private bool _isAttached;
    private DispatcherTimer? _caretTimer;
    private bool _caretVisible = true;
    private bool _isDraggingSelection;
    private double _preferredCaretX = -1;
    private string? _preeditText;
    private readonly RichDocTextInputMethodClient _imeClient;

    public FlowLayoutDocument? CurrentLayout => _layout;
    public FlowLayoutCache LayoutCache => _layoutCache;
    public event Action<Rect>? ScrollToRectRequested;
    public event Action? LayoutUpdatedMetrics;

    static RichDocumentCanvasControl()
    {
        FocusableProperty.OverrideDefaultValue<RichDocumentCanvasControl>(true);
        ClipToBoundsProperty.OverrideDefaultValue<RichDocumentCanvasControl>(true);
        TextInputMethodClientRequestedEvent.AddClassHandler<RichDocumentCanvasControl>(
            (ctrl, e) => e.Client = ctrl._imeClient);
    }

    public RichDocumentCanvasControl()
    {
        _imeClient = new RichDocTextInputMethodClient(this);
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Ibeam);
    }

    public void SetViewportMetrics(double viewportWidth, double scrollOffsetY, double viewportHeight)
    {
        bool scrollChanged = Math.Abs(_viewportTop - scrollOffsetY) >= 0.5 ||
                             Math.Abs(_viewportHeight - viewportHeight) >= 0.5;
        _viewportTop = Math.Max(0, double.IsFinite(scrollOffsetY) ? scrollOffsetY : 0);
        _viewportHeight = Math.Max(0, double.IsFinite(viewportHeight) ? viewportHeight : 0);

        if (double.IsFinite(viewportWidth) && viewportWidth > 50 && Math.Abs(_viewportWidth - viewportWidth) >= 1.5)
        {
            _viewportWidth = viewportWidth;
            InvalidateMeasure();
            InvalidateVisual();
            return;
        }

        if (scrollChanged)
        {
            InvalidateVisual();
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WorkspaceProperty)
        {
            if (change.OldValue is RichDocWorkspaceViewModel oldVm)
            {
                oldVm.RequestInvalidateCanvas -= OnWorkspaceInvalidate;
                oldVm.RequestScrollToBlockId -= OnScrollToBlockId;
                oldVm.RequestEnsurePositionVisible -= OnEnsurePositionVisible;
            }
            if (change.NewValue is RichDocWorkspaceViewModel newVm)
            {
                newVm.RequestInvalidateCanvas += OnWorkspaceInvalidate;
                newVm.RequestScrollToBlockId += OnScrollToBlockId;
                newVm.RequestEnsurePositionVisible += OnEnsurePositionVisible;
            }
            DisposeLayout();
            _layoutCache.Clear();
            _builtDocVersion = -1;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        PdfStudio.App.Themes.ThemeManager.ThemeChanged -= OnThemeChanged;
        PdfStudio.App.Themes.ThemeManager.ThemeChanged += OnThemeChanged;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        RefreshThemeResources();
        _caretTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(530) };
        _caretTimer.Tick += OnCaretBlinkTick;
        _caretTimer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _isAttached = false;
        PdfStudio.App.Themes.ThemeManager.ThemeChanged -= OnThemeChanged;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        if (_caretTimer is not null)
        {
            _caretTimer.Stop();
            _caretTimer.Tick -= OnCaretBlinkTick;
            _caretTimer = null;
        }
        DisposeLayout();
        _layoutCache.Dispose();
        _layoutCache = new FlowLayoutCache();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        RefreshThemeResources();
        InvalidateVisual();
    }

    private void OnThemeChanged(PdfStudio.App.Themes.ThemePreset _)
    {
        RefreshThemeResources();
        InvalidateVisual();
    }

    private void OnCaretBlinkTick(object? sender, EventArgs e)
    {
        if (!IsFocused) return;
        _caretVisible = !_caretVisible;
        InvalidateVisual();
    }

    private void ResetCaretBlink()
    {
        _caretVisible = true;
        InvalidateVisual();
        _imeClient.NotifyCursorAndTextChanged();
    }

    private void OnWorkspaceInvalidate()
    {
        if (Workspace is not null &&
            (Workspace.DocumentVersion != _builtDocVersion || Workspace.ZoomPercent != _builtZoom))
        {
            InvalidateMeasure();
        }
        InvalidateVisual();
        _imeClient.NotifyCursorAndTextChanged();
    }

    private void OnScrollToBlockId(Guid blockId)
    {
        BuildLayoutIfNeeded(ResolveLayoutWidth(Bounds.Width), notifyMetrics: true);
        var b = _layout?.AllBlocks.FirstOrDefault(x => x.BlockId == blockId);
        if (b is not null) ScrollToRectRequested?.Invoke(b.Bounds.Inflate(24));
    }

    private void OnEnsurePositionVisible(FlowPosition pos)
    {
        BuildLayoutIfNeeded(ResolveLayoutWidth(Bounds.Width), notifyMetrics: true);
        if (_layout is null) return;
        var caret = FlowLayoutEngine.GetCaretRect(_layout, pos);
        if (caret != default) ScrollToRectRequested?.Invoke(caret.Inflate(28));
    }

    private double ResolveLayoutWidth(double candidateWidth)
    {
        if (double.IsFinite(candidateWidth) && candidateWidth > 50) return candidateWidth;
        if (_viewportWidth > 50) return _viewportWidth;
        if (Bounds.Width > 50) return Bounds.Width;
        return 900;
    }

    public void EnsureLayout(double availWidth) => BuildLayoutIfNeeded(ResolveLayoutWidth(availWidth), notifyMetrics: false);

    private void BuildLayoutIfNeeded(double availWidth, bool notifyMetrics)
    {
        var vm = Workspace;
        if (vm is null) { DisposeLayout(); return; }
        double w = Math.Max(320, double.IsFinite(availWidth) ? availWidth : 900);
        if (_layout is not null &&
            _builtDocVersion == vm.DocumentVersion &&
            _builtZoom == vm.ZoomPercent &&
            Math.Abs(_builtWidth - w) < 2.0)
        {
            return;
        }

        DisposeLayout();
        _layout = FlowLayoutEngine.BuildLayout(vm.Document, w, vm.ZoomPercent, _layoutCache);
        _builtDocVersion = vm.DocumentVersion;
        _builtZoom = vm.ZoomPercent;
        _builtWidth = w;
        if (notifyMetrics)
        {
            SchedulePostLayoutMetricsNotification();
        }
    }

    private void SchedulePostLayoutMetricsNotification()
    {
        if (_metricsNotifyPending) return;
        _metricsNotifyPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _metricsNotifyPending = false;
            if (!_isAttached || Workspace is not { } vm || _layout is not { } layout) return;
            vm.UpdatePageCounts(FlowLayoutEngine.GetPageNumberForPosition(layout, vm.Selection.Active), layout.Pages.Count);
            LayoutUpdatedMetrics?.Invoke();
        }, DispatcherPriority.Loaded);
    }

    private void DisposeLayout()
    {
        _layout?.Dispose();
        _layout = null;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = ResolveLayoutWidth(availableSize.Width);
        BuildLayoutIfNeeded(w, notifyMetrics: true);
        return _layout?.TotalSize ?? new Size(864, 1104);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (double.IsFinite(finalSize.Width) && finalSize.Width > 50 && Math.Abs(_builtWidth - finalSize.Width) >= 2.0)
        {
            BuildLayoutIfNeeded(finalSize.Width, notifyMetrics: true);
        }
        return base.ArrangeOverride(finalSize);
    }

    private sealed class RichDocTextInputMethodClient : TextInputMethodClient
    {
        private readonly RichDocumentCanvasControl _owner;

        public RichDocTextInputMethodClient(RichDocumentCanvasControl owner) => _owner = owner;

        public override Visual TextViewVisual => _owner;
        public override bool SupportsPreedit => true;
        public override bool SupportsSurroundingText => true;

        public override string SurroundingText
        {
            get
            {
                var vm = _owner.Workspace;
                if (vm is null) return string.Empty;
                var idx = Math.Clamp(vm.Selection.Active.BlockIndex, 0, Math.Max(0, vm.Document.Blocks.Count - 1));
                return vm.Document.Blocks.Count > 0 ? vm.Document.Blocks[idx].GetPlainText() : string.Empty;
            }
        }

        public override Rect CursorRectangle
        {
            get
            {
                var vm = _owner.Workspace;
                if (vm is null || _owner._layout is null) return new Rect(0, 0, 1, 16);
                return FlowLayoutEngine.GetCaretRect(_owner._layout, vm.Selection.Active);
            }
        }

        public override TextSelection Selection
        {
            get
            {
                var vm = _owner.Workspace;
                if (vm is null) return new TextSelection(0, 0);
                var norm = vm.Selection.Normalized();
                int start = norm.Start.CharOffset;
                int end = norm.Start.BlockIndex == norm.End.BlockIndex ? norm.End.CharOffset : start;
                return new TextSelection(start, end);
            }
            set
            {
                var vm = _owner.Workspace;
                if (vm is null) return;
                int bIdx = vm.Selection.Active.BlockIndex;
                vm.SetSelectionFromCanvas(new FlowSelection(new FlowPosition(bIdx, value.Start), new FlowPosition(bIdx, value.End)));
            }
        }

        public override void SetPreeditText(string? preeditText)
        {
            _owner._preeditText = preeditText;
            _owner.InvalidateVisual();
        }

        public void NotifyCursorAndTextChanged()
        {
            RaiseCursorRectangleChanged();
            RaiseSurroundingTextChanged();
            RaiseSelectionChanged();
        }
    }
}
