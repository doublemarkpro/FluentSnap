using System.Drawing;

namespace FluentSnap.Pinning;

// All rectangles here refer to image pixels on the virtual desktop, excluding the border.
internal static class PinLayout
{
    public static (Rectangle Bounds, double Zoom) Initial(Size image, Rectangle? selection, Rectangle workArea)
    {
        if (selection is { Width: > 0, Height: > 0 } area &&
            area.Size == image && area.IntersectsWith(workArea))
        {
            return (area, 1);
        }

        // Imported images and pins whose monitor disappeared open centered and within reach.
        double scale = Math.Min(1, .8 * Math.Min((double)workArea.Width / image.Width,
            (double)workArea.Height / image.Height));
        var size = ScaledSize(image, scale);
        return (new Rectangle(workArea.X + (workArea.Width - size.Width) / 2,
            workArea.Y + (workArea.Height - size.Height) / 2, size.Width, size.Height), scale);
    }

    public static double WheelZoom(Size image, double current, int delta)
    {
        int side = Math.Max(image.Width, image.Height);
        double min = Math.Min(1, 32d / side);
        // Bound the compositor surface for large captures while keeping 1:1 available.
        double pixelLimit = Math.Sqrt(16_777_216d / image.Width / image.Height);
        double max = Math.Min(16, Math.Max(1, Math.Min(8192d / side, pixelLimit)));
        double target = current * Math.Pow(1.12, delta / 120d);
        // A huge imported panorama may initially fit at a scale below the usual minimum.
        return Math.Clamp(target, Math.Min(min, current), max);
    }

    public static Rectangle ZoomAt(Rectangle current, Size original, double zoom, Point anchor)
    {
        var size = ScaledSize(original, zoom);
        // Use the rounded dimensions to avoid accumulated drift on narrow and odd-sized images.
        int x = anchor.X - (int)Math.Round((anchor.X - current.X) * (double)size.Width / current.Width);
        int y = anchor.Y - (int)Math.Round((anchor.Y - current.Y) * (double)size.Height / current.Height);
        return new Rectangle(x, y, size.Width, size.Height);
    }

    private static Size ScaledSize(Size original, double scale) => new(
        Math.Max(1, (int)Math.Round(original.Width * scale)),
        Math.Max(1, (int)Math.Round(original.Height * scale)));
}
