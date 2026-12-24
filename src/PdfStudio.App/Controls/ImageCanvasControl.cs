using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using PdfStudio.App.Themes;
using PdfStudio.App.ViewModels;
using SkiaSharp;

namespace PdfStudio.App.Controls;

public sealed class ImageCanvasControl : Control
{
    private static readonly SKShader LightCheckerShader = CreateCheckerShader(
        new SKColor(0xF3, 0xF4, 0xF6),
        new SKColor(0xDF, 0xE3, 0xEC));

    private static readonly SKShader DarkCheckerShader = CreateCheckerShader(
        new SKColor(0x22, 0x25, 0x30),
        new SKColor(0x2B, 0x2F, 0x3D));

    private ImageWorkspaceViewModel? _vm;
    private SKBitmap? _cachedSourceBitmap;
    private SKImage? _cachedSkImage;
    private bool _isDarkTheme;
    private SKColor _cropAccentColor = new(0x52, 0x56, 0xC8);
    private double _panX;
    private double _panY;
    private bool _isPanning;
    private bool _isDraggingCrop;
    private Point _lastPointer;
    private Point _cropStartImgPt;

    public ImageCanvasControl()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    private static SKShader CreateCheckerShader(SKColor light, SKColor dark)
    {
        using var tile = new SKBitmap(20, 20, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(tile);
        canvas.Clear(light);
        using var darkPaint = new SKPaint { Color = dark, Style = SKPaintStyle.Fill };
        canvas.DrawRect(10, 0, 10, 10, darkPaint);
        canvas.DrawRect(0, 10, 10, 10, darkPaint);
        using var img = SKImage.FromBitmap(tile);
        return img.ToShader(SKShaderTileMode.Repeat, SKShaderTileMode.Repeat);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.RequestInvalidateCanvas -= InvalidateVisual;
            _vm.RequestFitToScreen -= FitToScreen;
        }

        base.OnDataContextChanged(e);

        _vm = DataContext as ImageWorkspaceViewModel;
        DisposeCachedImage();
        if (_vm is not null)
        {
            _vm.RequestInvalidateCanvas += InvalidateVisual;
            _vm.RequestFitToScreen += FitToScreen;
            _panX = 0;
            _panY = 0;
            InvalidateVisual();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ThemeManager.ThemeChanged -= OnThemeChanged;
        ThemeManager.ThemeChanged += OnThemeChanged;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        ActualThemeVariantChanged += OnActualThemeVariantChanged;
        RefreshThemeColors();
        if (_vm is not null)
        {
            _vm.RequestInvalidateCanvas -= InvalidateVisual;
            _vm.RequestFitToScreen -= FitToScreen;
            _vm.RequestInvalidateCanvas += InvalidateVisual;
            _vm.RequestFitToScreen += FitToScreen;
            InvalidateVisual();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ThemeManager.ThemeChanged -= OnThemeChanged;
        ActualThemeVariantChanged -= OnActualThemeVariantChanged;
        if (_vm is not null)
        {
            _vm.RequestInvalidateCanvas -= InvalidateVisual;
            _vm.RequestFitToScreen -= FitToScreen;
        }
        DisposeCachedImage();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnActualThemeVariantChanged(object? sender, EventArgs e)
    {
        RefreshThemeColors();
        InvalidateVisual();
    }

    private void OnThemeChanged(ThemePreset _)
    {
        RefreshThemeColors();
        InvalidateVisual();
    }

    private void RefreshThemeColors()
    {
        _isDarkTheme = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
        if (this.TryFindResource("M3PrimaryBrush", ActualThemeVariant, out var res) && res is ISolidColorBrush sb)
        {
            var c = sb.Color;
            _cropAccentColor = new SKColor(c.R, c.G, c.B, c.A);
        }
        else
        {
            _cropAccentColor = _isDarkTheme ? new SKColor(0xC2, 0xC1, 0xFF) : new SKColor(0x52, 0x56, 0xC8);
        }
    }

    private SKImage? EnsureCachedImage(SKBitmap bitmap)
    {
        if (ReferenceEquals(_cachedSourceBitmap, bitmap) && _cachedSkImage is not null)
        {
            return _cachedSkImage;
        }

        DisposeCachedImage();
        _cachedSourceBitmap = bitmap;
        _cachedSkImage = SKImage.FromBitmap(bitmap);
        return _cachedSkImage;
    }

    private void DisposeCachedImage()
    {
        _cachedSkImage?.Dispose();
        _cachedSkImage = null;
        _cachedSourceBitmap = null;
    }

    public void FitToScreen()
    {
        if (_vm is null || _vm.ImageWidth <= 0 || _vm.ImageHeight <= 0 || Bounds.Width <= 40 || Bounds.Height <= 80)
        {
            return;
        }

        double availW = Bounds.Width - 64;
        double availH = Bounds.Height - 120;
        double scale = Math.Min(availW / _vm.ImageWidth, availH / _vm.ImageHeight);
        _vm.ZoomPercent = Math.Clamp((int)Math.Round(scale * 100.0), 10, 800);
        _panX = 0;
        _panY = 0;
        InvalidateVisual();
    }

    private Rect GetImageDestRectDip()
    {
        if (_vm is null || _vm.ImageWidth <= 0 || _vm.ImageHeight <= 0)
            return default;

        double scale = _vm.ZoomPercent / 100.0;
        double w = _vm.ImageWidth * scale;
        double h = _vm.ImageHeight * scale;
        double x = (Bounds.Width - w) * 0.5 - _panX;
        double y = (Bounds.Height - h - 48) * 0.5 - _panY;
        return new Rect(x, y, w, h);
    }

    private Point ScreenToImagePixels(Point pos, Rect dest)
    {
        if (_vm is null || dest.Width <= 0 || dest.Height <= 0) return default;
        double ix = Math.Clamp((pos.X - dest.X) / dest.Width * _vm.ImageWidth, 0, _vm.ImageWidth);
        double iy = Math.Clamp((pos.Y - dest.Y) / dest.Height * _vm.ImageHeight, 0, _vm.ImageHeight);
        return new Point(ix, iy);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_vm is null) return;
        var props = e.GetCurrentPoint(this).Properties;
        var pos = e.GetPosition(this);

        if (props.IsLeftButtonPressed && _vm.IsCropping)
        {
            var dest = GetImageDestRectDip();
            if (dest.Contains(pos))
            {
                _isDraggingCrop = true;
                _cropStartImgPt = ScreenToImagePixels(pos, dest);
                _vm.SetCropRegion((int)_cropStartImgPt.X, (int)_cropStartImgPt.Y, 1, 1);
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }
        }

        if (props.IsLeftButtonPressed || props.IsMiddleButtonPressed)
        {
            _isPanning = true;
            _lastPointer = pos;
            Cursor = new Cursor(StandardCursorType.Hand);
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_vm is null) return;
        var pos = e.GetPosition(this);

        if (_isDraggingCrop)
        {
            var dest = GetImageDestRectDip();
            var cur = ScreenToImagePixels(pos, dest);
            int x = (int)Math.Min(_cropStartImgPt.X, cur.X);
            int y = (int)Math.Min(_cropStartImgPt.Y, cur.Y);
            int w = Math.Max(1, (int)Math.Abs(cur.X - _cropStartImgPt.X));
            int h = Math.Max(1, (int)Math.Abs(cur.Y - _cropStartImgPt.Y));
            _vm.SetCropRegion(x, y, w, h);
            InvalidateVisual();
            return;
        }

        if (_isPanning)
        {
            var delta = pos - _lastPointer;
            _lastPointer = pos;
            _panX -= delta.X;
            _panY -= delta.Y;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_isDraggingCrop || _isPanning)
        {
            _isDraggingCrop = false;
            _isPanning = false;
            Cursor = _vm?.IsCropping == true
                ? new Cursor(StandardCursorType.Cross)
                : new Cursor(StandardCursorType.Arrow);
            if (e.Pointer.Captured == this) e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_vm is null) return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Delta.Y > 0) _vm.ZoomInCommand.Execute(null);
            else if (e.Delta.Y < 0) _vm.ZoomOutCommand.Execute(null);
        }
        else
        {
            _panX -= e.Delta.X * 28;
            _panY -= e.Delta.Y * 28;
            InvalidateVisual();
        }
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_vm?.CurrentBitmap is not { } bmp || Bounds.Width <= 0 || Bounds.Height <= 0) return;

        var skImage = EnsureCachedImage(bmp);
        if (skImage is null) return;

        var dest = GetImageDestRectDip();
        SKRectI? cropRect = _vm.IsCropping
            ? new SKRectI(_vm.CropX, _vm.CropY, _vm.CropX + _vm.CropWidth, _vm.CropY + _vm.CropHeight)
            : null;

        context.Custom(new ImageDrawOperation(
            new Rect(0, 0, Bounds.Width, Bounds.Height),
            skImage,
            bmp.Width,
            bmp.Height,
            dest,
            cropRect,
            _isDarkTheme,
            _cropAccentColor));
    }

    private sealed class ImageDrawOperation(
        Rect bounds,
        SKImage image,
        int imageWidth,
        int imageHeight,
        Rect destRectDip,
        SKRectI? cropRectPx,
        bool isDarkTheme,
        SKColor cropAccentColor) : ICustomDrawOperation
    {
        private static readonly SKSamplingOptions HqSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

        public Rect Bounds { get; } = bounds;
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => Bounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null) return;
            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;

            var dest = new SKRect(
                (float)destRectDip.X,
                (float)destRectDip.Y,
                (float)(destRectDip.X + destRectDip.Width),
                (float)(destRectDip.Y + destRectDip.Height));

            // Drop shadow
            using var shadowMask = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 10f);
            using var shadowPaint = new SKPaint
            {
                Color = new SKColor(0, 0, 0, isDarkTheme ? (byte)0x70 : (byte)0x40),
                MaskFilter = shadowMask,
                IsAntialias = true
            };
            var shadow = dest;
            shadow.Offset(0f, 4f);
            canvas.DrawRect(shadow, shadowPaint);

            // Transparency checkerboard inside image rect (single tiled shader fill)
            canvas.Save();
            canvas.ClipRect(dest);
            using var checkerPaint = new SKPaint
            {
                Shader = isDarkTheme ? DarkCheckerShader : LightCheckerShader,
                Style = SKPaintStyle.Fill
            };
            canvas.DrawRect(dest, checkerPaint);

            // Image
            using var imgPaint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(image, dest, HqSampling, imgPaint);

            // Crop overlay
            if (cropRectPx is { } crop && imageWidth > 0 && imageHeight > 0)
            {
                float sx = dest.Width / imageWidth;
                float sy = dest.Height / imageHeight;
                var cr = new SKRect(
                    dest.Left + crop.Left * sx,
                    dest.Top + crop.Top * sy,
                    dest.Left + crop.Right * sx,
                    dest.Top + crop.Bottom * sy);

                using var dimPaint = new SKPaint { Color = new SKColor(0, 0, 0, 0x88), Style = SKPaintStyle.Fill };
                canvas.DrawRect(new SKRect(dest.Left, dest.Top, dest.Right, cr.Top), dimPaint);
                canvas.DrawRect(new SKRect(dest.Left, cr.Bottom, dest.Right, dest.Bottom), dimPaint);
                canvas.DrawRect(new SKRect(dest.Left, cr.Top, cr.Left, cr.Bottom), dimPaint);
                canvas.DrawRect(new SKRect(cr.Right, cr.Top, dest.Right, cr.Bottom), dimPaint);

                using var cropStroke = new SKPaint
                {
                    Color = cropAccentColor,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 2f,
                    IsAntialias = true
                };
                canvas.DrawRect(cr, cropStroke);
            }

            canvas.Restore();
        }
    }
}
