using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace PdfStudio.App.Motion;

public enum M3EntrancePreset
{
    None,
    Dialog,
    PopoverTopRight,
    PopoverTopCenter,
    SlideLeft,
    SlideRight,
    SlideUp,
    Backstage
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
        public bool WasVisible;
        public EventHandler? PendingLayoutHandler;
    }

    private static readonly ConditionalWeakTable<Visual, EntranceSubscription> Subscriptions = new();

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

    static M3Motion()
    {
        EnableImplicitOffsetProperty.Changed.AddClassHandler<Visual>(OnImplicitPropertyChanged);
        EnableImplicitOpacityProperty.Changed.AddClassHandler<Visual>(OnImplicitPropertyChanged);
        EntrancePresetProperty.Changed.AddClassHandler<Visual>(OnEntrancePresetChanged);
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
                ClearPendingLayout(visual, state);
                state.Hooked = false;
            }
            return;
        }

        if (!state.Hooked)
        {
            state.WasVisible = visual.IsVisible;
            visual.AttachedToVisualTree += VisualOnAttachedForEntrance;
            visual.PropertyChanged += VisualOnPropertyChangedForEntrance;
            state.Hooked = true;
        }

        if (visual.IsAttachedToVisualTree() && visual.IsVisible)
        {
            ScheduleEntrance(visual, preset, state);
        }
    }

    private static void VisualOnAttachedForEntrance(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Visual visual && visual.IsVisible)
        {
            var preset = GetEntrancePreset(visual);
            if (preset != M3EntrancePreset.None)
            {
                var state = Subscriptions.GetOrCreateValue(visual);
                state.WasVisible = true;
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
        bool isNowVisible = e.GetNewValue<bool>();
        bool wasVisible = state.WasVisible;
        state.WasVisible = isNowVisible;

        if (!isNowVisible)
        {
            ClearPendingLayout(visual, state);
            return;
        }

        if (!wasVisible && visual.IsAttachedToVisualTree())
        {
            var preset = GetEntrancePreset(visual);
            if (preset != M3EntrancePreset.None)
            {
                ScheduleEntrance(visual, preset, state);
            }
        }
    }

    private static void ClearPendingLayout(Visual visual, EntranceSubscription state)
    {
        if (state.PendingLayoutHandler is not null && visual is Layoutable layoutable)
        {
            layoutable.LayoutUpdated -= state.PendingLayoutHandler;
            state.PendingLayoutHandler = null;
        }
    }

    private static void ScheduleEntrance(Visual visual, M3EntrancePreset preset, EntranceSubscription state)
    {
        if (M3MotionSettings.ReduceMotion)
        {
            return;
        }

        ClearPendingLayout(visual, state);

        if (visual.Bounds.Width <= 0.5 || visual.Bounds.Height <= 0.5)
        {
            if (visual is Layoutable layoutable)
            {
                EventHandler? handler = null;
                handler = (_, _) =>
                {
                    if (!visual.IsVisible)
                    {
                        ClearPendingLayout(visual, state);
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

        Dispatcher.UIThread.Post(() =>
        {
            if (visual.IsVisible && visual.IsAttachedToVisualTree())
            {
                RunEntranceAnimation(visual, preset);
            }
        }, DispatcherPriority.Render);
    }

    private static void RunEntranceAnimation(Visual visual, M3EntrancePreset preset)
    {
        if (M3MotionSettings.ReduceMotion)
        {
            return;
        }

        var compVisual = ElementComposition.GetElementVisual(visual);
        if (compVisual is null)
        {
            return;
        }

        var compositor = compVisual.Compositor;
        double w = Math.Max(1.0, visual.Bounds.Width);
        double h = Math.Max(1.0, visual.Bounds.Height);

        Vector3D centerPoint = preset switch
        {
            M3EntrancePreset.Dialog => new Vector3D(w * 0.5, h * 0.5, 0),
            M3EntrancePreset.PopoverTopRight => new Vector3D(w, 0, 0),
            M3EntrancePreset.PopoverTopCenter => new Vector3D(w * 0.5, 0, 0),
            M3EntrancePreset.SlideLeft => new Vector3D(0, h * 0.5, 0),
            M3EntrancePreset.SlideRight => new Vector3D(w, h * 0.5, 0),
            M3EntrancePreset.SlideUp => new Vector3D(w * 0.5, h, 0),
            M3EntrancePreset.Backstage => new Vector3D(0, h * 0.5, 0),
            _ => new Vector3D(w * 0.5, h * 0.5, 0)
        };
        compVisual.CenterPoint = centerPoint;

        var (startScale, startTranslation, spatialDuration, spatialEasing, opacityDuration, opacityEasing) = preset switch
        {
            M3EntrancePreset.Dialog => (
                new Vector3D(0.95, 0.95, 1.0),
                new Vector3D(0, 8, 0),
                TimeSpan.FromMilliseconds(320),
                (Easing)M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(150),
                (Easing)M3MotionTokens.EffectsFast),
            M3EntrancePreset.PopoverTopRight or M3EntrancePreset.PopoverTopCenter => (
                new Vector3D(0.96, 0.96, 1.0),
                new Vector3D(0, -6, 0),
                TimeSpan.FromMilliseconds(260),
                M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(130),
                M3MotionTokens.EffectsFast),
            M3EntrancePreset.SlideLeft => (
                new Vector3D(1.0, 1.0, 1.0),
                new Vector3D(-16, 0, 0),
                TimeSpan.FromMilliseconds(320),
                M3MotionTokens.SpatialDefault,
                TimeSpan.FromMilliseconds(150),
                M3MotionTokens.EffectsFast),
            M3EntrancePreset.SlideRight => (
                new Vector3D(1.0, 1.0, 1.0),
                new Vector3D(16, 0, 0),
                TimeSpan.FromMilliseconds(320),
                M3MotionTokens.SpatialDefault,
                TimeSpan.FromMilliseconds(150),
                M3MotionTokens.EffectsFast),
            M3EntrancePreset.SlideUp => (
                new Vector3D(1.0, 1.0, 1.0),
                new Vector3D(0, 10, 0),
                TimeSpan.FromMilliseconds(240),
                M3MotionTokens.SpatialFast,
                TimeSpan.FromMilliseconds(130),
                M3MotionTokens.EffectsFast),
            M3EntrancePreset.Backstage => (
                new Vector3D(1.0, 1.0, 1.0),
                new Vector3D(-20, 0, 0),
                TimeSpan.FromMilliseconds(360),
                M3MotionTokens.SpatialDefault,
                TimeSpan.FromMilliseconds(180),
                M3MotionTokens.EffectsDefault),
            _ => (
                new Vector3D(1.0, 1.0, 1.0),
                new Vector3D(0, 0, 0),
                M3MotionTokens.SpatialFastDuration,
                M3MotionTokens.SpatialFast,
                M3MotionTokens.EffectsFastDuration,
                M3MotionTokens.EffectsFast)
        };

        var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.InsertKeyFrame(0f, 0f);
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
}
