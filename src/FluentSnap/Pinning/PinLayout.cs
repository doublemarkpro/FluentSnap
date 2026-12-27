using System.Drawing;
using System.Drawing.Drawing2D;

namespace FluentSnap.Pinning;

internal static class PinLayout
{
    // Clipboard PNGs have no window metadata. Read the top edge up to the
    // first opaque pixel once, then check for matching curves on all corners.
    public static int CornerRadius(Bitmap image)
    {
        int limit = Math.Min(48, Math.Min(image.Width, image.Height) / 2);
        if (limit < 4 || !Image.IsAlphaPixelFormat(image.PixelFormat) || image.GetPixel(0, 0).A != 0)
            return 0;

        int radius = 1;
        while (radius < limit && image.GetPixel(radius, 0).A < 255) radius++;
        if (radius < 4) return 0;
        foreach (int x in new[] { 0, image.Width - 1 })
        foreach (int y in new[] { 0, image.Height - 1 })
        {
            int dx = x == 0 ? 1 : -1, dy = y == 0 ? 1 : -1;
            byte Alpha(int u, int v) => image.GetPixel(x + dx * u, y + dy * v).A;
            if (Alpha(0, 0) != 0 || Alpha(0, radius / 3) >= 128 || Alpha(radius / 3, 0) >= 128 ||
                Alpha(0, radius) < 240 || Alpha(radius, 0) < 240 || Alpha(radius / 2, radius / 2) < 240)
                return 0;
        }
        return radius;
    }

    public static (Region Clip, int Corner) RoundedRegion(Size client, Size image, int radius)
    {
        // The one-pixel frame sits outside the bitmap at every zoom level.
        float scale = Math.Min((client.Width - 2f) / image.Width, (client.Height - 2f) / image.Height);
        float outer = 1 + radius * scale;
        // GDI+ rounds subpixel arcs differently on opposite sides of an HWND.
        // Mirror the few rows intersected by a corner so the outline stays
        // symmetric, including a small dialog zoomed down to half size.
        using var path = new GraphicsPath();
        int row = 0;
        for (; row < client.Height / 2 && row < outer; row++)
        {
            double y = outer - row - .5;
            int cut = (int)Math.Round(outer - Math.Sqrt(outer * outer - y * y));
            if (cut <= 0) break;
            int width = client.Width - 2 * cut;
            path.AddRectangle(new Rectangle(cut, row, width, 1));
            path.AddRectangle(new Rectangle(cut, client.Height - row - 1, width, 1));
        }
        path.AddRectangle(new Rectangle(0, row, client.Width, client.Height - 2 * row));
        return (new Region(path), (int)Math.Ceiling(outer));
    }

    // Position and zoom refer to image pixels on the virtual desktop, excluding the border.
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
