using System.Drawing;

namespace FluentSnap.Capture;

internal static class Selection
{
    public static Rectangle WindowAt(List<Rectangle> windows, Point point)
    {
        foreach (var bounds in windows)
            if (bounds.Contains(point)) return bounds;
        return Rectangle.Empty;
    }

    public static Rectangle DragBounds(Point start, Point end, Size size)
    {
        if (start.X == end.X || start.Y == end.Y)
            return Rectangle.Empty;

        // Let a drag all the way to the desktop edge include its last pixel.
        int right = Math.Max(start.X, end.X), bottom = Math.Max(start.Y, end.Y);
        var rect = Rectangle.FromLTRB(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
            right == size.Width - 1 ? size.Width : right,
            bottom == size.Height - 1 ? size.Height : bottom);
        rect.Intersect(new Rectangle(Point.Empty, size));
        return rect.Width > 0 && rect.Height > 0 ? rect : Rectangle.Empty;
    }

    public static void DrawFrame(Graphics graphics, Bitmap frame, Rectangle selection, float scale)
    {
        graphics.DrawImageUnscaled(frame, Point.Empty);
        var state = graphics.Save();
        graphics.ExcludeClip(selection);
        using var dim = new SolidBrush(Color.FromArgb(108, 8, 16, 32));
        graphics.FillRectangle(dim, new Rectangle(Point.Empty, frame.Size));
        graphics.Restore(state);

        if (selection.IsEmpty)
            return;
        using var pen = new Pen(Color.FromArgb(0, 103, 192), 2 * scale);
        graphics.DrawRectangle(pen, Rectangle.Inflate(selection, 1, 1));
        graphics.DrawRectangle(Pens.White, selection);
    }
}
