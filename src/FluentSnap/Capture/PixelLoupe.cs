using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace FluentSnap.Capture;

// All geometry is in frozen-frame pixels. Only the readout uses desktop coordinates.
internal static class PixelLoupe
{
    private const int Columns = 17, Rows = 9;

    private static int CellSize(Rectangle monitor, float scale)
    {
        int desired = (int)MathF.Round(10 * (float.IsFinite(scale) && scale > 0 ? scale : 1),
            MidpointRounding.AwayFromZero);
        // At the screen center the lens must fit fully to one side of the pointer.
        int fit = Math.Min(monitor.Width / (Columns + 2), monitor.Height / (Rows + 7));
        int side = Math.Max(monitor.Width / (2 * (Columns + 4)), monitor.Height / (2 * (Rows + 9)));
        return Math.Min(Math.Clamp(desired, 6, 60), Math.Min(fit, side));
    }

    // Includes the shadow. Invalidate both the previous and new bounds when the pointer moves.
    public static Rectangle Bounds(Point cursor, Rectangle monitor, float scale, Rectangle selection, Rectangle avoid)
    {
        if (!monitor.Contains(cursor)) return Rectangle.Empty;
        int cell = CellSize(monitor, scale);
        if (cell < 5) return Rectangle.Empty;
        int width = (Columns + 2) * cell, height = (Rows + 7) * cell;
        int gap = 2 * cell;
        int right = cursor.X + gap, left = cursor.X - width - gap;
        int bottom = cursor.Y + gap, top = cursor.Y - height - gap;
        int cx = cursor.X - width / 2, cy = cursor.Y - height / 2;
        ReadOnlySpan<Point> candidates = stackalloc Point[]
        {
            new(right, bottom), new(left, bottom), new(right, top), new(left, top),
            new(right, cy), new(left, cy), new(cx, bottom), new(cx, top),
            new(right, avoid.Bottom + cell), new(left, avoid.Bottom + cell),
            new(right, avoid.Top - height - cell), new(left, avoid.Top - height - cell)
        };

        static int Overlap(Rectangle a, Rectangle b)
        {
            var common = Rectangle.Intersect(a, b);
            return common.Width * common.Height;
        }

        long best = long.MaxValue;
        var result = Rectangle.Empty;
        var pointer = new Rectangle(cursor.X - cell, cursor.Y - cell, cell * 2 + 1, cell * 2 + 1);
        foreach (var p in avoid.IsEmpty ? candidates[..8] : candidates)
        {
            if (Math.Abs(p.Y - cy) > height + gap) continue;
            var box = new Rectangle(Math.Clamp(p.X, monitor.Left, monitor.Right - width),
                Math.Clamp(p.Y, monitor.Top, monitor.Bottom - height), width, height);
            if (box.IntersectsWith(pointer)) continue;
            // Preserve the size hint first, then cover as little of the active selection as possible.
            long score = Overlap(box, avoid) * (width * height + 1L) + Overlap(box, selection);
            if (score >= best) continue;
            result = box;
            best = score;
            if (best == 0) break;
        }
        return result;
    }

    public static void Draw(Graphics canvas, Bitmap frame, Point cursor, Point desktopOrigin, Rectangle monitor,
        float scale, Rectangle selection, Rectangle avoid)
    {
        var frameBounds = new Rectangle(Point.Empty, frame.Size);
        monitor = monitor.IsEmpty ? frameBounds : Rectangle.Intersect(monitor, frameBounds);
        var bounds = Bounds(cursor, monitor, scale, selection, avoid);
        if (bounds.IsEmpty || !canvas.IsVisible(bounds)) return;

        int cell = CellSize(monitor, scale);
        float u = cell / 10f;
        var view = new Rectangle(bounds.Left + cell, bounds.Top + cell, Columns * cell, Rows * cell);
        var panel = RectangleF.Inflate(bounds, -4 * u, -4 * u);
        var radius = new SizeF(11 * u, 11 * u);
        var state = canvas.Save();
        try
        {
            canvas.SetClip(bounds, CombineMode.Intersect);
            canvas.CompositingMode = CompositingMode.SourceOver;
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            using var shadow = new SolidBrush(Color.FromArgb(38, 5, 14, 26));
            using var surface = new SolidBrush(Color.FromArgb(252, 24, 32, 46));
            using var outline = new Pen(Color.FromArgb(100, Color.White), u);
            canvas.FillRoundedRectangle(shadow, RectangleF.Inflate(panel, 3 * u, 3 * u), radius);
            canvas.FillRoundedRectangle(surface, panel, radius);
            canvas.DrawRoundedRectangle(outline, panel, radius);
            DrawPixels(canvas, frame, monitor, cursor, view, cell);
            var color = frame.GetPixel(cursor.X, cursor.Y);
            cursor.Offset(desktopOrigin);
            DrawReadout(canvas, view, cell, color, cursor);
        }
        finally { canvas.Restore(state); }
    }

    private static void DrawPixels(Graphics g, Bitmap frame, Rectangle monitor, Point cursor, Rectangle view, int cell)
    {
        var state = g.Save();
        float u = cell / 10f;
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(view, new SizeF(6 * u, 6 * u));
        g.SetClip(path, CombineMode.Intersect);
        g.SmoothingMode = SmoothingMode.None;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var sample = new Rectangle(cursor.X - Columns / 2, cursor.Y - Rows / 2, Columns, Rows);
        var source = Rectangle.Intersect(sample, monitor);
        // Clip instead of shifting or stretching at the monitor edge. The cursor's pixel stays centered.
        var target = new Rectangle(view.Left + (source.Left - sample.Left) * cell,
            view.Top + (source.Top - sample.Top) * cell, source.Width * cell, source.Height * cell);
        g.DrawImage(frame, target, source, GraphicsUnit.Pixel);

        g.PixelOffsetMode = PixelOffsetMode.Default;
        using var grid = new Pen(Color.FromArgb(59, 68, 88, 112));
        for (int x = view.Left + cell; x < view.Right; x += cell)
            g.DrawLine(grid, x, view.Top, x, view.Bottom);
        for (int y = view.Top + cell; y < view.Bottom; y += cell)
            g.DrawLine(grid, view.Left, y, view.Right, y);

        int l = view.Left + Columns / 2 * cell, t = view.Top + Rows / 2 * cell;
        int mx = l + cell / 2, my = t + cell / 2;
        void Cross(Pen pen)
        {
            g.DrawLine(pen, view.Left, my, l, my);
            g.DrawLine(pen, l + cell, my, view.Right, my);
            g.DrawLine(pen, mx, view.Top, mx, t);
            g.DrawLine(pen, mx, t + cell, mx, view.Bottom);
            g.DrawRectangle(pen, l, t, cell, cell);
        }
        using var contrast = new Pen(Color.FromArgb(190, 10, 25, 42), Math.Max(3, MathF.Round(3 * u)));
        using var accent = new Pen(Color.FromArgb(62, 215, 255), Math.Max(1, MathF.Round(u)));
        Cross(contrast);
        Cross(accent);
        g.Restore(state);
    }

    internal static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static void DrawReadout(Graphics g, Rectangle view, int cell, Color color, Point cursor)
    {
        float u = cell / 10f, x = view.Left + 5 * u, y = view.Bottom;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var hexFont = new Font("Consolas", 16 * u, FontStyle.Bold, GraphicsUnit.Pixel);
        using var smallFont = new Font("Consolas", 13 * u, GraphicsUnit.Pixel);
        using var swatch = new SolidBrush(color);
        using var edge = new Pen(Color.FromArgb(155, Color.White), u);
        using var muted = new SolidBrush(Color.FromArgb(194, 210, 229));
        var chip = new RectangleF(x, y + 9 * u, 15 * u, 15 * u);
        var corner = new SizeF(4 * u, 4 * u);
        g.FillRoundedRectangle(swatch, chip, corner);
        g.DrawRoundedRectangle(edge, chip, corner);
        using var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center };
        g.DrawString(Hex(color), hexFont, Brushes.White, new PointF(x + 23 * u, y + 17 * u), format);
        g.DrawString($"X {cursor.X}", smallFont, muted, new PointF(x, y + 39 * u), format);
        g.DrawString($"Y {cursor.Y}", smallFont, muted, new PointF(x + 84 * u, y + 39 * u), format);
        format.Alignment = StringAlignment.Far;
        g.DrawString($"{cell}×", smallFont, muted, new PointF(view.Right - 5 * u, y + 17 * u), format);
    }
}
