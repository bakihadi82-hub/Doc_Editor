using SkiaSharp;

namespace PdfStudio.Core.Formats.Pptx;

/// <summary>
/// High-DPI SkiaSharp slide renderer for PPTX decks. Disposes all intermediate native resources deterministically.
/// </summary>
public static class PptxSlideRenderer
{
    public static SKBitmap RenderSlide(PptxPresentationData deck, PptxSlideData slide, int widthPx, int heightPx)
    {
        int w = Math.Max(16, widthPx);
        int h = Math.Max(16, heightPx);
        var bitmap = new SKBitmap(w, h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);

        var bgColor = ParseColor(slide.BackgroundHex, SKColors.White);
        canvas.Clear(bgColor);

        double srcW = Math.Max(1, deck.SlideWidthPx);
        double srcH = Math.Max(1, deck.SlideHeightPx);
        canvas.Scale((float)(w / srcW), (float)(h / srcH));

        if (slide.BackgroundImageBytes is { Length: > 0 } bgBytes)
        {
            using var bgBmp = SKBitmap.Decode(bgBytes);
            if (bgBmp is not null)
                canvas.DrawBitmap(bgBmp, new SKRect(0, 0, (float)srcW, (float)srcH));
        }

        foreach (var el in slide.Elements)
        {
            var rect = new SKRect((float)el.X, (float)el.Y, (float)(el.X + el.Width), (float)(el.Y + el.Height));
            if (el.Kind == PptxElementKind.Image && el.ImageBytes is { Length: > 0 } imgBytes)
            {
                using var imgBmp = SKBitmap.Decode(imgBytes);
                if (imgBmp is not null)
                    canvas.DrawBitmap(imgBmp, rect);
                continue;
            }

            if (el.Kind == PptxElementKind.Table && el.TableRows.Count > 0)
            {
                DrawTable(canvas, rect, el);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(el.FillHex))
            {
                using var fillPaint = new SKPaint { Color = ParseColor(el.FillHex, SKColors.Transparent), Style = SKPaintStyle.Fill, IsAntialias = true };
                canvas.DrawRect(rect, fillPaint);
            }

            if (!string.IsNullOrWhiteSpace(el.StrokeHex) && el.StrokeWidthPx > 0)
            {
                using var strokePaint = new SKPaint
                {
                    Color = ParseColor(el.StrokeHex, SKColors.Gray),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)Math.Max(0.75, el.StrokeWidthPx),
                    IsAntialias = true
                };
                canvas.DrawRect(rect, strokePaint);
            }

            if (el.Paragraphs.Count > 0)
                DrawTextBody(canvas, rect, el.Paragraphs);
        }

        return bitmap;
    }

    private static void DrawTextBody(SKCanvas canvas, SKRect bounds, List<PptxTextParagraph> paragraphs)
    {
        float pad = 8f;
        float x0 = bounds.Left + pad;
        float y = bounds.Top + pad;
        float maxW = Math.Max(20f, bounds.Width - pad * 2);

        canvas.Save();
        canvas.ClipRect(bounds);
        foreach (var para in paragraphs)
        {
            string rawText = (para.IsBullet ? "• " : string.Empty) + para.PlainText;
            var firstRun = para.Runs.FirstOrDefault() ?? new PptxTextRun();
            float fontPx = (float)Math.Clamp(firstRun.FontSizePt * 96.0 / 72.0, 9.0, 120.0);
            var weight = firstRun.IsBold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal;
            var slant = firstRun.IsItalic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright;
            using var typeface = SKTypeface.FromFamilyName(firstRun.FontFamily, weight, SKFontStyleWidth.Normal, slant)
                                 ?? SKTypeface.Default;
            using var font = new SKFont(typeface, fontPx) { Edging = SKFontEdging.Antialias };
            using var paint = new SKPaint
            {
                Color = ParseColor(firstRun.ColorHex, new SKColor(0x1F, 0x1F, 0x1F)),
                IsAntialias = true
            };

            float lineH = fontPx * 1.25f;
            foreach (string line in WrapLines(rawText, font, maxW))
            {
                float drawX = x0;
                if (para.Alignment == "Center")
                    drawX = x0 + Math.Max(0, (maxW - font.MeasureText(line)) * 0.5f);
                else if (para.Alignment == "Right")
                    drawX = x0 + Math.Max(0, maxW - font.MeasureText(line));
                canvas.DrawText(line, drawX, y + fontPx * 0.9f, SKTextAlign.Left, font, paint);
                y += lineH;
            }
            y += lineH * 0.2f;
        }
        canvas.Restore();
    }

    private static void DrawTable(SKCanvas canvas, SKRect bounds, PptxSlideElement el)
    {
        int rows = el.TableRows.Count;
        int cols = Math.Max(1, el.TableRows.Max(r => r.Count));
        float rowH = Math.Max(18f, bounds.Height / rows);
        float colW = Math.Max(24f, bounds.Width / cols);

        using var borderPaint = new SKPaint { Color = new SKColor(0xC6, 0xC6, 0xC6), Style = SKPaintStyle.Stroke, StrokeWidth = 1f };
        using var headerBg = new SKPaint { Color = new SKColor(0xE8, 0xEE, 0xF7), Style = SKPaintStyle.Fill };
        using var textPaint = new SKPaint { Color = new SKColor(0x1F, 0x1F, 0x1F), IsAntialias = true };
        using var headerFont = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default, 13f);
        using var cellFont = new SKFont(SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal) ?? SKTypeface.Default, 12.5f);

        for (int r = 0; r < rows; r++)
        {
            float y = bounds.Top + r * rowH;
            for (int c = 0; c < cols; c++)
            {
                float x = bounds.Left + c * colW;
                var cellRect = new SKRect(x, y, x + colW, y + rowH);
                if (r == 0) canvas.DrawRect(cellRect, headerBg);
                canvas.DrawRect(cellRect, borderPaint);
                string txt = c < el.TableRows[r].Count ? el.TableRows[r][c] : string.Empty;
                canvas.DrawText(txt, x + 6, y + rowH * 0.65f, SKTextAlign.Left, r == 0 ? headerFont : cellFont, textPaint);
            }
        }
    }

    private static IEnumerable<string> WrapLines(string text, SKFont font, float maxW)
    {
        foreach (string hard in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (hard.Length == 0) { yield return string.Empty; continue; }
            var line = new System.Text.StringBuilder();
            foreach (string word in hard.Split(' '))
            {
                string cand = line.Length == 0 ? word : $"{line} {word}";
                if (font.MeasureText(cand) <= maxW || line.Length == 0)
                {
                    line.Clear();
                    line.Append(cand);
                }
                else
                {
                    yield return line.ToString();
                    line.Clear();
                    line.Append(word);
                }
            }
            if (line.Length > 0) yield return line.ToString();
        }
    }

    private static SKColor ParseColor(string? hex, SKColor fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        return SKColor.TryParse(hex, out var c) ? c : fallback;
    }
}
