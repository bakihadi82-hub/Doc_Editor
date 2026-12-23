using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace PdfStudio.App.Controls.M3;

/// <summary>
/// Renders official Material Symbols Rounded StreamGeometry paths (viewBox="0 -960 960 960")
/// on their exact optical 960x960 grid without Stretch="Uniform" distortion.
/// Automatically inherits TextElement.Foreground from parent buttons and controls.
/// </summary>
public sealed class SymbolIcon : Control
{
    private const double OpticalGridSize = 960.0;

    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<SymbolIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<SymbolIcon, double>(nameof(IconSize), defaultValue: 16.0);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<SymbolIcon>();

    static SymbolIcon()
    {
        AffectsMeasure<SymbolIcon>(IconSizeProperty);
        AffectsRender<SymbolIcon>(DataProperty, IconSizeProperty, ForegroundProperty);
    }

    public SymbolIcon()
    {
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public double IconSize
    {
        get => GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double size = Math.Max(0.0, IconSize);
        return new Size(size, size);
    }

    public override void Render(DrawingContext context)
    {
        var geometry = Data;
        var brush = Foreground;
        if (geometry is null || brush is null)
        {
            return;
        }

        double width = Bounds.Width > 0 ? Bounds.Width : IconSize;
        double height = Bounds.Height > 0 ? Bounds.Height : IconSize;
        double renderSize = Math.Min(width, height);
        if (renderSize <= 0.0)
        {
            return;
        }

        double scale = renderSize / OpticalGridSize;
        double dx = (width - renderSize) * 0.5;
        double dy = (height - renderSize) * 0.5;

        // Material Symbols viewBox is (0, -960, 960, 960), so translate Y by +960 before scaling.
        var matrix = Matrix.CreateTranslation(0.0, OpticalGridSize)
                     * Matrix.CreateScale(scale, scale)
                     * Matrix.CreateTranslation(dx, dy);

        using (context.PushTransform(matrix))
        {
            context.DrawGeometry(brush, null, geometry);
        }
    }
}
