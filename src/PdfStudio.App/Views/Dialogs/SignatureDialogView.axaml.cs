using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using PdfStudio.App.ViewModels;
using SkiaSharp;

namespace PdfStudio.App.Views.Dialogs;

public partial class SignatureDialogView : UserControl
{
    private MainWindowViewModel? _vm;
    private readonly List<List<Point>> _signatureStrokes = [];
    private List<Point>? _activeSignatureStroke;
    private Polyline? _activeSignaturePolyline;

    public SignatureDialogView()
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
            _vm.RequestClearSignaturePad += ClearSignaturePadVisuals;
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
            _vm.RequestClearSignaturePad -= ClearSignaturePadVisuals;
            _vm = null;
        }
    }

    private void SignatureBackdrop_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.CloseSignatureModalCommand.Execute(null);
        }
    }

    private void ClearSignaturePadVisuals()
    {
        _signatureStrokes.Clear();
        _activeSignatureStroke = null;
        _activeSignaturePolyline = null;
        SignaturePadCanvas.Children.Clear();
    }

    private void SignaturePad_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(SignaturePadCanvas).Properties.IsLeftButtonPressed) return;
        var pos = e.GetPosition(SignaturePadCanvas);
        _activeSignatureStroke = [pos];
        _signatureStrokes.Add(_activeSignatureStroke);

        _activeSignaturePolyline = new Polyline
        {
            Stroke = Brushes.Black,
            StrokeThickness = 2.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Points = [pos]
        };
        SignaturePadCanvas.Children.Add(_activeSignaturePolyline);
        e.Pointer.Capture(SignaturePadCanvas);
        e.Handled = true;
    }

    private void SignaturePad_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_activeSignatureStroke is null || _activeSignaturePolyline is null) return;
        var pos = e.GetPosition(SignaturePadCanvas);
        var clamped = new Point(
            Math.Clamp(pos.X, 0, SignaturePadCanvas.Bounds.Width),
            Math.Clamp(pos.Y, 0, SignaturePadCanvas.Bounds.Height));
        _activeSignatureStroke.Add(clamped);
        _activeSignaturePolyline.Points.Add(clamped);
    }

    private void SignaturePad_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == SignaturePadCanvas)
        {
            e.Pointer.Capture(null);
        }
        _activeSignatureStroke = null;
        _activeSignaturePolyline = null;
    }

    private void PlaceDrawnSignature_OnClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || _signatureStrokes.Count == 0) return;

        int width = Math.Max(1, (int)Math.Round(SignaturePadCanvas.Bounds.Width > 1 ? SignaturePadCanvas.Bounds.Width : 440));
        int height = Math.Max(1, (int)Math.Round(SignaturePadCanvas.Bounds.Height > 1 ? SignaturePadCanvas.Bounds.Height : 180));

        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        using var paint = new SKPaint
        {
            Color = new SKColor(0x11, 0x18, 0x27, 0xFF),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3f,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round,
            IsAntialias = true
        };

        foreach (var stroke in _signatureStrokes)
        {
            if (stroke.Count < 2) continue;
            using var path = new SKPath();
            path.MoveTo((float)stroke[0].X, (float)stroke[0].Y);
            for (int i = 1; i < stroke.Count; i++)
            {
                path.LineTo((float)stroke[i].X, (float)stroke[i].Y);
            }
            canvas.DrawPath(path, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        vm.ApplySignatureBytes(data.ToArray());
        ClearSignaturePadVisuals();
    }
}
