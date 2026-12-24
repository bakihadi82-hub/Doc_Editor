using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Transformation;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;

namespace PdfStudio.App.Motion;

public enum M3EntrancePreset
{
    None,
    Dialog,
    PopoverTopRight,
    PopoverTopLeft,
    PopoverTopCenter,
    SlideLeft,
    SlideRight,
    SlideUp,
    Backstage,
    TabContent
}

/// <summary>
/// GPU-composited Material 3 Expressive motion behaviors powered by Avalonia 12
/// CompositionVisual and ImplicitAnimations. Never animates layout properties (Width/Height/Margin).
/// </summary>
public static class M3Motion
{
    private sealed class EntranceSubscription
    {
        public bool Hooked;
        public bool WasOpen;
        public int TriggerCount;
        public EventHandler? PendingLayoutHandler;
    }

    private static readonly ConditionalWeakTable<Visual, EntranceSubscription> Subscriptions = new();
    private static bool _globalPopupsEnabled;

    public static readonly AttachedProperty<bool> EnableImplicitOffsetProperty =
        AvaloniaProperty.RegisterAttached<Visual, bool>(
            "EnableImplicitOffset",
            typeof(M3Motion),
            defaultValue: false);

    public static readonly AttachedProperty<bool> EnableImplicitOpacityProperty =
        AvaloniaProperty.RegisterAttached<Visual, bool>(
            "EnableImplicitOpacity",
            typeof(M3Motion),
            defaultValue: false);

    public static readonly AttachedProperty<M3EntrancePreset> EntrancePresetProperty =
        AvaloniaProperty.RegisterAttached<Visual, M3EntrancePreset>(
            "EntrancePreset",
            typeof(M3Motion),
            defaultValue: M3EntrancePreset.None);

    public static readonly AttachedProperty<bool> IsOpenProperty =
        AvaloniaProperty.RegisterAttached<Visual, bool>(
            "IsOpen",
            typeof(M3Motion),
            defaultValue: true);

    static M3Motion()
    {
        EnableImplicitOffsetProperty.Changed.AddClassHandler<Visual>(OnImplicitPropertyChanged);
        EnableImplicitOpacityProperty.Changed.AddClassHandler<Visual>(OnImplicitPropertyChanged);
        EntrancePresetProperty.Changed.AddClassHandler<Visual>(OnEntrancePresetChanged);
        IsOpenProperty.Changed.AddClassHandler<Visual>(OnIsOpenChanged);
    }

    public static bool GetEnableImplicitOffset(Visual element) =>
        element.GetValue(EnableImplicitOffsetProperty);

    public static void SetEnableImplicitOffset(Visual element, bool value) =>
        element.SetValue(EnableImplicitOffsetProperty, value);

    public static bool GetEnableImplicitOpacity(Visual element) =>
        element.GetValue(EnableImplicitOpacityProperty);

    public static void SetEnableImplicitOpacity(Visual element, bool value) =>
        element.SetValue(EnableImplicitOpacityProperty, value);

    public static M3EntrancePreset GetEntrancePreset(Visual element) =>
        element.GetValue(EntrancePresetProperty);

    public static void SetEntrancePreset(Visual element, M3EntrancePreset value) =>
        element.SetValue(EntrancePresetProperty, value);

    public static bool GetIsOpen(Visual element) =>
        element.GetValue(IsOpenProperty);

    public static void SetIsOpen(Visual element, bool value) =>
        element.SetValue(IsOpenProperty, value);

    public static int GetEntranceTriggerCount(Visual element) =>
        Subscriptions.TryGetValue(element, out var state) ? state.TriggerCount : 0;

    /// <summary>
    /// Hooks all MenuFlyoutPresenter popups globally so context and ribbon menus spring open automatically.
    /// </summary>
    public static void EnableGlobalPopupEntrances()
    {
        if (_globalPopupsEnabled) return;
        _globalPopupsEnabled = true;

        Control.LoadedEvent.AddClassHandler<MenuFlyoutPresenter>((presenter, _) =>
        {
            RunEntranceAnimation(presenter, M3EntrancePreset.PopoverTopLeft);
        });
    }

    private static void OnImplicitPropertyChanged(Visual visual, AvaloniaPropertyChangedEventArgs args)
    {
        if (visual.IsAttachedToVisualTree())
        {
            ApplyImplicitAnimations(visual);
        }

        visual.AttachedToVisualTree -= VisualOnAttachedForImplicit;
        if (GetEnableImplicitOffset(visual) || GetEnableImplicitOpacity(visual))
        {
            visual.AttachedToVisualTree += VisualOnAttachedForImplicit;
        }
    }

    private static void VisualOnAttachedForImplicit(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Visual visual)
        {
            ApplyImplicitAnimations(visual);
        }
    }

    public static void ApplyImplicitAnimations(Visual visual)
    {
        var compVisual = ElementComposition.GetElementVisual(visual);
        if (compVisual is null)
        {
            return;
        }

        if (M3MotionSettings.ReduceMotion)
        {
            compVisual.ImplicitAnimations = null;
            return;
        }

        bool wantOffset = GetEnableImplicitOffset(visual);
        bool wantOpacity = GetEnableImplicitOpacity(visual);
        if (!wantOffset && !wantOpacity)
        {
            compVisual.ImplicitAnimations = null;
            return;
        }

        var compositor = compVisual.Compositor;
        var implicitAnimations = compositor.CreateImplicitAnimationCollection();

        if (wantOffset)
        {
            var offsetAnim = compositor.CreateVector3DKeyFrameAnimation();
            offsetAnim.Target = "Offset";
            offsetAnim.InsertExpressionKeyFrame(1f, "this.FinalValue", M3MotionTokens.SpatialFast);
            offsetAnim.Duration = M3MotionTokens.SpatialFastDuration;
            implicitAnimations["Offset"] = offsetAnim;
        }

        if (wantOpacity)
        {
            var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.Target = "Opacity";
            opacityAnim.InsertExpressionKeyFrame(1f, "this.FinalValue", M3MotionTokens.EffectsFast);
            opacityAnim.Duration = M3MotionTokens.EffectsFastDuration;
            implicitAnimations["Opacity"] = opacityAnim;
        }

        compVisual.ImplicitAnimations = implicitAnimations;
    }

    private static bool IsEffectivelyOpen(Visual visual) => GetIsOpen(visual) && visual.IsVisible;

    private static void OnEntrancePresetChanged(Visual visual, AvaloniaPropertyChangedEventArgs args)
    {
        var preset = args.GetNewValue<M3EntrancePreset>();
        var state = Subscriptions.GetOrCreateValue(visual);

        if (preset == M3EntrancePreset.None)
        {
            if (state.Hooked)
            {
                visual.AttachedToVisualTree -= VisualOnAttachedForEntrance;
                visual.PropertyChanged -= VisualOnPropertyChangedForEntrance;
                ClearPendingLayout(visual, state, restoreOpacity: true);
                state.Hooked = false;
                state.WasOpen = false;
            }
            return;
        }

        if (!state.Hooked)
        {
            state.WasOpen = visual.IsAttachedToVisualTree() && IsEffectivelyOpen(visual);
            visual.AttachedToVisualTree += VisualOnAttachedForEntrance;
            visual.PropertyChanged += VisualOnPropertyChangedForEntrance;
            state.Hooked = true;
        }

        if (state.WasOpen)
        {
            ScheduleEntrance(visual, preset, state);
        }
    }

    private static void OnIsOpenChanged(Visual visual, AvaloniaPropertyChangedEventArgs e)
    {
        var state = Subscriptions.GetOrCreateValue(visual);
        var preset = GetEntrancePreset(visual);
        bool isNowOpen = visual.IsAttachedToVisualTree() && IsEffectivelyOpen(visual);
        bool wasOpen = state.WasOpen;
        state.WasOpen = isNowOpen;

        if (!isNowOpen)
        {
            ClearPendingLayout(visual, state, restoreOpacity: true);
            return;
        }

        if (!wasOpen && preset != M3EntrancePreset.None)
        {
            ScheduleEntrance(visual, preset, state);
        }
    }

    private static void VisualOnAttachedForEntrance(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Visual visual && IsEffectivelyOpen(visual))
        {
            var preset = GetEntrancePreset(visual);
            if (preset != M3EntrancePreset.None)
            {
                var state = Subscriptions.GetOrCreateValue(visual);
                state.WasOpen = true;
                ScheduleEntrance(visual, preset, state);
            }
        }
    }

    private static void VisualOnPropertyChangedForEntrance(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is not Visual visual || e.Property != Visual.IsVisibleProperty)
        {
            return;
        }

        var state = Subscriptions.GetOrCreateValue(visual);
        bool isNowOpen = visual.IsAttachedToVisualTree() && IsEffectivelyOpen(visual);
        bool wasOpen = state.WasOpen;
        state.WasOpen = isNowOpen;

        if (!isNowOpen)
        {
            ClearPendingLayout(visual, state, restoreOpacity: true);
            return;
        }

        if (!wasOpen)
        {
            var preset = GetEntrancePreset(visual);
            if (preset != M3EntrancePreset.None)
            {
                ScheduleEntrance(visual, preset, state);
            }
        }
    }

    private static void ClearPendingLayout(Visual visual, EntranceSubscription state, bool restoreOpacity = false)
    {
        if (state.PendingLayoutHandler is not null && visual is Layoutable layoutable)
        {
            layoutable.LayoutUpdated -= state.PendingLayoutHandler;
            state.PendingLayoutHandler = null;
            if (restoreOpacity && ElementComposition.GetElementVisual(visual) is { } compVisual)
            {
                compVisual.Opacity = 1f;
            }
        }
    }

    private static void ScheduleEntrance(Visual visual, M3EntrancePreset preset, EntranceSubscription state)
    {
        if (preset == M3EntrancePreset.None)
        {
            return;
        }

        ClearPendingLayout(visual, state);
        state.TriggerCount++;

        if (visual.Bounds.Width <= 0.5 || visual.Bounds.Height <= 0.5)
        {
            if (ElementComposition.GetElementVisual(visual) is { } preComp)
            {
                preComp.Opacity = 0f;
            }

            if (visual is Layoutable layoutable)
            {
                EventHandler? handler = null;
                handler = (_, _) =>
                {
                    if (!IsEffectivelyOpen(visual))
                    {
                        ClearPendingLayout(visual, state, restoreOpacity: true);
                        return;
                    }

                    if (visual.Bounds.Width > 0.5 && visual.Bounds.Height > 0.5)
                    {
                        ClearPendingLayout(visual, state);
                        RunEntranceAnimation(visual, preset);
                    }
                };
                state.PendingLayoutHandler = handler;
                layoutable.LayoutUpdated += handler;
            }
            return;
        }

        RunEntranceAnimation(visual, preset);
    }

    private static void RunEntranceAnimation(Visual visual, M3EntrancePreset preset)
    {
        var compVisual = ElementComposition.GetElementVisual(visual);
        if (compVisual is null)
        {
            return;
        }

        var compositor = compVisual.Compositor;
        if (M3MotionSettings.ReduceMotion)
        {
            var reduceOpacityAnim = compositor.CreateScalarKeyFrameAnimation();
            reduceOpacityAnim.InsertKeyFrame(0f, 0f);
            reduceOpacityAnim.InsertKeyFrame(1f, 1f, M3MotionTokens.EffectsFast);
            reduceOpacityAnim.Duration = TimeSpan.FromMilliseconds(120);
            compVisual.StartAnimation("Opacity", reduceOpacityAnim);
            return;
        }

        double w = Math.Max(1.0, visual.Bounds.Width);
        double h = Math.Max(1.0, visual.Bounds.Height);

        Vector3D centerPoint = preset switch
        {
            M3EntrancePreset.Dialog => new Vector3D(w * 0.5, h * 0.5, 0),
            M3EntrancePreset.PopoverTopRight => new Vector3D(w, 0, 0),
            M3EntrancePreset.PopoverTopLeft => new Vector3D(0, 0, 0),
            M3EntrancePreset.PopoverTopCenter => new Vector3D(w * 0.5, 0, 0),
            M3EntrancePreset.SlideLeft => new Vector3D(0, h * 0.5, 0),
            M3EntrancePreset.SlideRight => new Vector3D(w, h * 0.5, 0),
            M3EntrancePreset.SlideUp => new Vector3D(w * 0.5, h, 0),
            M3EntrancePreset.Backstage => new Vector3D(0, h * 0.5, 0),
            M3EntrancePreset.TabContent => new Vector3D(w * 0.5, h * 0.5, 0),
            _ => new Vector3D(w * 0.5, h * 0.5, 0)
        };
        compVisual.CenterPoint = centerPoint;

        var (startScale, startTranslation, startOpacity, spatialDuration, spatialEasing, opacityDuration, opacityEasing) = preset switch
        {
            M3EntrancePreset.Dialog => (
                new Vector3D(0.88, 0.88, 1.0),
                new Vector3D(0, 18, 0),
                0f,
                TimeSpan.FromMilliseconds(380),
                (Easing)M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(160),
                (Easing)M3MotionTokens.EffectsFast),
            M3EntrancePreset.PopoverTopRight => (
                new Vector3D(0.86, 0.86, 1.0),
                new Vector3D(6, -12, 0),
                0f,
                TimeSpan.FromMilliseconds(320),
                (Easing)M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(140),
                (Easing)M3MotionTokens.EffectsFast),
            M3EntrancePreset.PopoverTopLeft => (
                new Vector3D(0.86, 0.86, 1.0),
                new Vector3D(-6, -12, 0),
                0f,
                TimeSpan.FromMilliseconds(320),
                (Easing)M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(140),
                (Easing)M3MotionTokens.EffectsFast),
            M3EntrancePreset.PopoverTopCenter => (
                new Vector3D(0.88, 0.88, 1.0),
                new Vector3D(0, -10, 0),
                0f,
                TimeSpan.FromMilliseconds(320),
                (Easing)M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(140),
                (Easing)M3MotionTokens.EffectsFast),
            M3EntrancePreset.SlideLeft => (
                new Vector3D(0.96, 1.0, 1.0),
                new Vector3D(-28, 0, 0),
                0f,
                TimeSpan.FromMilliseconds(350),
                (Easing)M3MotionTokens.SpatialDefault,
                TimeSpan.FromMilliseconds(160),
                (Easing)M3MotionTokens.EffectsFast),
            M3EntrancePreset.SlideRight => (
                new Vector3D(0.96, 1.0, 1.0),
                new Vector3D(28, 0, 0),
                0f,
                TimeSpan.FromMilliseconds(350),
                (Easing)M3MotionTokens.SpatialDefault,
                TimeSpan.FromMilliseconds(160),
                (Easing)M3MotionTokens.EffectsFast),
            M3EntrancePreset.SlideUp => (
                new Vector3D(0.88, 0.88, 1.0),
                new Vector3D(0, 14, 0),
                0f,
                TimeSpan.FromMilliseconds(300),
                (Easing)M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(140),
                (Easing)M3MotionTokens.EffectsFast),
            M3EntrancePreset.Backstage => (
                new Vector3D(0.985, 0.985, 1.0),
                new Vector3D(-32, 0, 0),
                0f,
                TimeSpan.FromMilliseconds(380),
                (Easing)M3MotionTokens.SpatialDefault,
                TimeSpan.FromMilliseconds(180),
                (Easing)M3MotionTokens.EffectsDefault),
            M3EntrancePreset.TabContent => (
                new Vector3D(1.0, 1.0, 1.0),
                new Vector3D(14, 0, 0),
                0.35f,
                TimeSpan.FromMilliseconds(240),
                (Easing)M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(140),
                (Easing)M3MotionTokens.EffectsFast),
            _ => (
                new Vector3D(1.0, 1.0, 1.0),
                new Vector3D(0, 0, 0),
                0f,
                M3MotionTokens.SpatialFastDuration,
                (Easing)M3MotionTokens.SpatialFast,
                M3MotionTokens.EffectsFastDuration,
                (Easing)M3MotionTokens.EffectsFast)
        };

        var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.InsertKeyFrame(0f, startOpacity);
        opacityAnim.InsertKeyFrame(1f, 1f, opacityEasing);
        opacityAnim.Duration = opacityDuration;
        compVisual.StartAnimation("Opacity", opacityAnim);

        if (startScale != new Vector3D(1.0, 1.0, 1.0))
        {
            var scaleAnim = compositor.CreateVector3DKeyFrameAnimation();
            scaleAnim.InsertKeyFrame(0f, startScale);
            scaleAnim.InsertKeyFrame(1f, new Vector3D(1.0, 1.0, 1.0), spatialEasing);
            scaleAnim.Duration = spatialDuration;
            compVisual.StartAnimation("Scale", scaleAnim);
        }

        if (startTranslation != default)
        {
            var translationAnim = compositor.CreateVector3DKeyFrameAnimation();
            translationAnim.InsertKeyFrame(0f, startTranslation);
            translationAnim.InsertKeyFrame(1f, new Vector3D(0, 0, 0), spatialEasing);
            translationAnim.Duration = spatialDuration;
            compVisual.StartAnimation("Translation", translationAnim);
        }
    }

    /// <summary>
    /// Glides a horizontal pill/underline indicator to align with activeTarget inside container
    /// without animating layout Margin/Left properties.
    /// </summary>
    public static void UpdateHorizontalIndicator(
        Visual container,
        Border indicator,
        Control? activeTarget,
        double horizontalInset = 10.0,
        bool animate = true)
    {
        if (activeTarget is null || !activeTarget.IsVisible || activeTarget.Bounds.Width <= 0)
        {
            indicator.Opacity = 0;
            return;
        }

        var pt = activeTarget.TranslatePoint(new Point(0, 0), container);
        if (pt is null)
        {
            return;
        }

        double targetWidth = Math.Max(16.0, activeTarget.Bounds.Width - horizontalInset * 2.0);
        double targetX = pt.Value.X + (activeTarget.Bounds.Width - targetWidth) * 0.5;
        bool shouldSnap = !animate || M3MotionSettings.ReduceMotion || indicator.Opacity < 0.01;

        var savedTransitions = indicator.Transitions;
        try
        {
            if (shouldSnap)
            {
                indicator.Transitions = null;
            }
            indicator.Width = targetWidth;
            indicator.RenderTransform = TransformOperations.Parse(
                FormattableString.Invariant($"translateX({targetX:F2}px)"));
            indicator.Opacity = 1;
        }
        finally
        {
            if (shouldSnap)
            {
                indicator.Transitions = savedTransitions;
            }
        }
    }

    /// <summary>
    /// Glides a vertical pill indicator to align with activeTarget inside container
    /// using GPU-composited translateY.
    /// </summary>
    public static void UpdateVerticalIndicator(
        Visual container,
        Border indicator,
        Control? activeTarget,
        bool animate = true)
    {
        if (activeTarget is null || !activeTarget.IsVisible || activeTarget.Bounds.Height <= 0)
        {
            indicator.Opacity = 0;
            return;
        }

        var pt = activeTarget.TranslatePoint(new Point(0, 0), container);
        if (pt is null)
        {
            return;
        }

        bool shouldSnap = !animate || M3MotionSettings.ReduceMotion || indicator.Opacity < 0.01;
        var savedTransitions = indicator.Transitions;
        try
        {
            if (shouldSnap)
            {
                indicator.Transitions = null;
            }
            indicator.RenderTransform = TransformOperations.Parse(
                FormattableString.Invariant($"translateY({pt.Value.Y:F2}px)"));
            indicator.Opacity = 1;
        }
        finally
        {
            if (shouldSnap)
            {
                indicator.Transitions = savedTransitions;
            }
        }
    }

    /// <summary>
    /// Plays a short GPU-composited directional slide and fade when switching tab/page content.
    /// </summary>
    public static void PlayDirectionalSlide(
        Visual? contentVisual,
        int direction,
        double distancePx = 18.0,
        bool vertical = false)
    {
        if (contentVisual is null) return;
        var compVisual = ElementComposition.GetElementVisual(contentVisual);
        if (compVisual is null) return;

        var compositor = compVisual.Compositor;
        if (M3MotionSettings.ReduceMotion)
        {
            var reduceOpacity = compositor.CreateScalarKeyFrameAnimation();
            reduceOpacity.InsertKeyFrame(0f, 0.6f);
            reduceOpacity.InsertKeyFrame(1f, 1f, M3MotionTokens.EffectsFast);
            reduceOpacity.Duration = TimeSpan.FromMilliseconds(100);
            compVisual.StartAnimation("Opacity", reduceOpacity);
            return;
        }

        int dir = direction < 0 ? -1 : 1;
        var startTranslation = vertical
            ? new Vector3D(0, dir * distancePx, 0)
            : new Vector3D(dir * distancePx, 0, 0);

        var translationAnim = compositor.CreateVector3DKeyFrameAnimation();
        translationAnim.InsertKeyFrame(0f, startTranslation);
        translationAnim.InsertKeyFrame(1f, new Vector3D(0, 0, 0), M3MotionTokens.SpatialFast);
        translationAnim.Duration = TimeSpan.FromMilliseconds(250);
        compVisual.StartAnimation("Translation", translationAnim);

        var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.InsertKeyFrame(0f, 0.45f);
        opacityAnim.InsertKeyFrame(1f, 1f, M3MotionTokens.EffectsFast);
        opacityAnim.Duration = TimeSpan.FromMilliseconds(140);
        compVisual.StartAnimation("Opacity", opacityAnim);
    }
}
