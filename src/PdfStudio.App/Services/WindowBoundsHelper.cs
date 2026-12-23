using Avalonia;

namespace PdfStudio.App.Services;

/// <summary>
/// Validates and clamps persisted window bounds against currently connected monitor working areas
/// so windows never reopen off-screen after monitor layout changes.
/// </summary>
public static class WindowBoundsHelper
{
    private const int MinVisibleWidthPx = 120;
    private const int MinVisibleHeightPx = 60;

    public static PixelRect ValidateAndClampBounds(
        PixelRect desired,
        IReadOnlyList<PixelRect> workingAreas,
        PixelSize minSize)
    {
        int clampedMinW = Math.Max(1, minSize.Width);
        int clampedMinH = Math.Max(1, minSize.Height);
        int desiredW = Math.Max(clampedMinW, desired.Width);
        int desiredH = Math.Max(clampedMinH, desired.Height);

        if (workingAreas is null || workingAreas.Count == 0)
        {
            return new PixelRect(desired.X, desired.Y, desiredW, desiredH);
        }

        PixelRect? bestArea = null;
        long bestOverlapArea = 0;

        PixelRect grabRect = new(desired.X, desired.Y, desiredW, Math.Min(desiredH, MinVisibleHeightPx));
        foreach (PixelRect area in workingAreas)
        {
            PixelRect overlap = grabRect.Intersect(area);
            if (overlap.Width >= MinVisibleWidthPx && overlap.Height >= MinVisibleHeightPx)
            {
                long areaPx = (long)overlap.Width * overlap.Height;
                if (areaPx > bestOverlapArea)
                {
                    bestOverlapArea = areaPx;
                    bestArea = area;
                }
            }
        }

        if (bestArea is null)
        {
            foreach (PixelRect area in workingAreas)
            {
                PixelRect full = new(desired.X, desired.Y, desiredW, desiredH);
                PixelRect overlap = full.Intersect(area);
                if (overlap.Width >= MinVisibleWidthPx && overlap.Height >= MinVisibleHeightPx)
                {
                    long areaPx = (long)overlap.Width * overlap.Height;
                    if (areaPx > bestOverlapArea)
                    {
                        bestOverlapArea = areaPx;
                        bestArea = area;
                    }
                }
            }
        }

        if (bestArea is PixelRect target)
        {
            int w = ClampSize(desiredW, clampedMinW, target.Width);
            int h = ClampSize(desiredH, clampedMinH, target.Height);
            int x = Math.Clamp(desired.X, target.X - w + MinVisibleWidthPx, target.Right - MinVisibleWidthPx);
            int y = Math.Clamp(desired.Y, target.Y, Math.Max(target.Y, target.Bottom - MinVisibleHeightPx));
            return new PixelRect(x, y, w, h);
        }

        // Off-screen (e.g., disconnected secondary monitor): clamp size and recenter on primary working area.
        PixelRect primary = workingAreas[0];
        int finalW = ClampSize(desiredW, clampedMinW, primary.Width);
        int finalH = ClampSize(desiredH, clampedMinH, primary.Height);
        int centeredX = primary.X + Math.Max(0, (primary.Width - finalW) / 2);
        int centeredY = primary.Y + Math.Max(0, (primary.Height - finalH) / 2);
        return new PixelRect(centeredX, centeredY, finalW, finalH);
    }

    private static int ClampSize(int desired, int min, int max)
    {
        if (max <= 0) return Math.Max(1, desired);
        if (max < min) return max;
        return Math.Clamp(desired, min, max);
    }
}
