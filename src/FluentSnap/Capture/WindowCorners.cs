using System.Drawing;
using System.Drawing.Imaging;

namespace FluentSnap.Capture;

// DWM gives us the outer rectangle, but the frozen desktop has already been
// composited. Estimate the corner from the two outside edges, not from a
// single background color (each corner may sit over a different window).
internal static class WindowCorners
{
    internal const int MinimumSide = 12;

    internal static int DefaultRadius(float scale) => Math.Clamp((int)Math.Round(8 * scale), 4, 48);

    internal static int Detect(Bitmap frame, Rectangle area, float scale)
    {
        int side = Math.Min(area.Width, area.Height);
        if (side < 32 || area == new Rectangle(Point.Empty, frame.Size)) return 0;

        int typical = DefaultRadius(scale);
        int limit = Math.Min(Math.Min(48, typical * 2), side / 2 - 3);
        Span<int> matches = stackalloc int[4];
        int count = 0;
        foreach (int x in new[] { area.Left, area.Right - 1 })
        foreach (int y in new[] { area.Top, area.Bottom - 1 })
        {
            int horizontal = Transition(frame, x, y, x == area.Left ? 1 : -1, 0, limit);
            if (horizontal == 0) continue;
            int vertical = Transition(frame, x, y, 0, y == area.Top ? 1 : -1, limit);
            if (vertical == 0 || Math.Abs(horizontal - vertical) > 2) continue;
            matches[count++] = (horizontal + vertical + 1) / 2;
        }
        if (count < 3) return 0;
        matches[..count].Sort();
        // Require three matching corners. Ignore one noisy or obscured corner.
        if (matches[2] - matches[0] > 2 && (count < 4 || matches[3] - matches[1] > 2)) return 0;
        int radius = matches[count / 2];
        if (Math.Abs(radius - typical) <= 1) return typical;
        if (Math.Abs(radius - typical / 2) <= 1) return Math.Max(4, typical / 2);
        return Math.Clamp(radius, 4, limit);
    }

    private static int Transition(Bitmap frame, int x, int y, int dx, int dy, int limit)
    {
        Color Sample(int i) => frame.GetPixel(x + dx * i, y + dy * i);
        Color edge = Sample(limit + 2);
        int Delta(int i)
        {
            var pixel = Sample(i);
            return Math.Max(Math.Abs(edge.R - pixel.R), Math.Max(Math.Abs(edge.G - pixel.G), Math.Abs(edge.B - pixel.B)));
        }

        // Walk back along the straight edge to where its coverage starts
        // changing. A single different pixel or a hard rectangular step
        // (common for borders and titles) isn't enough evidence for a curve.
        int end = limit + 1;
        while (end >= 0 && Delta(end) <= 3) end--;
        if (end < 2 || end >= limit) return 0;
        int contrast = Delta(0);
        if (contrast < 16) return 0;
        for (int i = end; i > 0; i--)
        {
            int delta = Delta(i);
            if (delta > 3 && delta < contrast - 4) return end + 1;
        }
        return 0;
    }

    internal static Bitmap Crop(Bitmap frame, Rectangle area, int radius, bool cleanEdge)
    {
        if (radius == 0) return frame.Clone(area, frame.PixelFormat);
        var image = frame.Clone(area, PixelFormat.Format32bppArgb);
        try
        {
            Apply(image, radius, cleanEdge);
            return image;
        }
        catch { image.Dispose(); throw; }
    }

    // Only visit the four corner squares. Clear hidden RGB too so the PNG
    // cannot reveal pixels from a window underneath by ignoring alpha.
    internal static void Apply(Bitmap image, int radius, bool cleanEdge = false)
    {
        for (int y = 0; y < radius; y++)
        for (int x = 0; x < radius; x++)
        {
            double dx = radius - x - .5, dy = radius - y - .5;
            double coverage = radius + .5 - Math.Sqrt(dx * dx + dy * dy);
            if (coverage >= 1) break;
            int alpha = (int)Math.Round(255 * Math.Max(0, coverage));
            for (int corner = 0; corner < 4; corner++)
            {
                int X(int offset) => (corner & 1) == 0 ? offset : image.Width - 1 - offset;
                int Y(int offset) => (corner & 2) == 0 ? offset : image.Height - 1 - offset;
                int px = X(x), py = Y(y);
                if (alpha == 0)
                {
                    image.SetPixel(px, py, Color.FromArgb(0));
                    continue;
                }
                // The captured antialiasing already includes desktop colors.
                // Use the nearby opaque frame color only for detected arcs.
                Color color = cleanEdge
                    ? image.GetPixel(X(x >= y ? radius : 0), Y(x >= y ? 0 : radius))
                    : image.GetPixel(px, py);
                image.SetPixel(px, py, Color.FromArgb(Math.Min(alpha, color.A), color));
            }
        }
    }
}
