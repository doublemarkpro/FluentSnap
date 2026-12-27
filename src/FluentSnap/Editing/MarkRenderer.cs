using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace FluentSnap.Editing;

internal enum MarkTool { Rectangle, Ellipse, Arrow, Pen, Mosaic, Cover, Text }

internal sealed record Mark(MarkTool Tool, Color Color, float Width, PointF[] Points, string? Text = null);

internal static class MarkStyle
{
    internal static readonly Color[] Colors =
    [
        Color.FromArgb(229, 54, 64), Color.FromArgb(255, 183, 21), Color.FromArgb(20, 164, 97),
        Color.FromArgb(25, 113, 241), Color.FromArgb(136, 77, 229), Color.FromArgb(32, 34, 40), Color.White
    ];
    internal static readonly string[] Names = ["红色", "黄色", "绿色", "蓝色", "紫色", "黑色", "白色"];
}

internal static class MarkRenderer
{
    // Coordinates and stroke widths are in source pixels, independent of preview zoom.
    public static Bitmap Render(Bitmap original, IEnumerable<Mark> marks, int cornerRadius = 0)
    {
        var output = original.Clone(new Rectangle(Point.Empty, original.Size), PixelFormat.Format32bppArgb);
        try
        {
            using (var canvas = Graphics.FromImage(output))
            {
                foreach (var mark in marks)
                {
                    if (mark.Tool == MarkTool.Mosaic)
                        Pixelate(canvas, output, mark);
                    else
                        Draw(canvas, mark);
                }
            }
            // An annotation crossing the boundary must not fill a transparent corner.
            if (cornerRadius > 0) Capture.WindowCorners.Apply(output, cornerRadius);
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    // Drawing the composed pixels prevents a later mosaic revealing an earlier solid cover.
    private static void Pixelate(Graphics canvas, Bitmap frame, Mark mark)
    {
        if (mark.Points.Length < 2) return;
        var a = mark.Points[0];
        var b = mark.Points[^1];
        var box = Rectangle.FromLTRB((int)MathF.Floor(MathF.Min(a.X, b.X)), (int)MathF.Floor(MathF.Min(a.Y, b.Y)),
            (int)MathF.Ceiling(MathF.Max(a.X, b.X)), (int)MathF.Ceiling(MathF.Max(a.Y, b.Y)));
        box.Intersect(new Rectangle(Point.Empty, frame.Size));
        if (box.Width <= 0 || box.Height <= 0) return;
        int block = Math.Max(6, (int)MathF.Round(mark.Width * 4));
        using var reduced = new Bitmap(Math.Max(1, box.Width / block), Math.Max(1, box.Height / block));
        canvas.Flush();
        using (var sample = Graphics.FromImage(reduced))
        {
            sample.InterpolationMode = InterpolationMode.HighQualityBilinear;
            sample.PixelOffsetMode = PixelOffsetMode.Half;
            sample.DrawImage(frame, new Rectangle(Point.Empty, reduced.Size), box, GraphicsUnit.Pixel);
        }
        var state = canvas.Save();
        canvas.PixelOffsetMode = PixelOffsetMode.Half;
        canvas.InterpolationMode = InterpolationMode.NearestNeighbor;
        canvas.CompositingMode = CompositingMode.SourceCopy;
        canvas.DrawImage(reduced, box, new Rectangle(Point.Empty, reduced.Size), GraphicsUnit.Pixel);
        canvas.Restore(state);
    }

    public static void DrawPreview(Graphics g, Bitmap source, IEnumerable<Mark> marks)
    {
        var list = marks as IReadOnlyCollection<Mark> ?? marks.ToArray();
        var state = g.Save();
        try
        {
            g.PixelOffsetMode = PixelOffsetMode.Half;
            var area = new Rectangle(Point.Empty, source.Size);
            if (list.Any(m => m.Tool == MarkTool.Mosaic))
            {
                using var composite = Render(source, list);
                g.DrawImage(composite, area, area, GraphicsUnit.Pixel);
                return;
            }
            g.DrawImage(source, area, area, GraphicsUnit.Pixel);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            foreach (var mark in list) Draw(g, mark);
        }
        finally { g.Restore(state); }
    }

    public static void Draw(Graphics canvas, Mark mark)
    {
        var points = mark.Points;
        if (points.Length == 0)
            return;

        var state = canvas.Save();
        try
        {
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            canvas.CompositingMode = CompositingMode.SourceOver;
            var start = points[0];
            var end = points[^1];
            switch (mark.Tool)
            {
                case MarkTool.Pen:
                    if (points.Length == 1)
                    {
                        using var dot = new SolidBrush(mark.Color);
                        var radius = mark.Width / 2;
                        canvas.FillEllipse(dot, start.X - radius, start.Y - radius, mark.Width, mark.Width);
                        break;
                    }

                    using (var pen = new Pen(mark.Color, mark.Width)
                    {
                        StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
                    })
                        canvas.DrawLines(pen, points);
                    break;
                case MarkTool.Arrow:
                    DrawArrow(canvas, start, end, mark);
                    break;
                case MarkTool.Rectangle:
                case MarkTool.Ellipse:
                case MarkTool.Cover:
                    DrawBox(canvas, start, end, mark);
                    break;
                case MarkTool.Text when !string.IsNullOrWhiteSpace(mark.Text):
                    using (var font = new Font("Microsoft YaHei UI", Math.Max(6, mark.Width * 6), FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var ink = new SolidBrush(mark.Color))
                    {
                        canvas.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        canvas.DrawString(mark.Text, font, ink, start, StringFormat.GenericTypographic);
                    }
                    break;
            }
        }
        finally
        {
            canvas.Restore(state);
        }
    }

    private static void DrawBox(Graphics canvas, PointF start, PointF end, Mark mark)
    {
        if (start.X == end.X || start.Y == end.Y)
            return;
        float left = Math.Min(start.X, end.X), top = Math.Min(start.Y, end.Y);
        float right = Math.Max(start.X, end.X), bottom = Math.Max(start.Y, end.Y);
        if (mark.Tool is MarkTool.Rectangle or MarkTool.Ellipse)
        {
            using var border = new Pen(mark.Color, mark.Width);
            if (mark.Tool == MarkTool.Ellipse)
                canvas.DrawEllipse(border, left, top, right - left, bottom - top);
            else
                canvas.DrawRectangle(border, left, top, right - left, bottom - top);
            return;
        }

        // Cover every touched pixel, including partially selected edge pixels.
        canvas.SmoothingMode = SmoothingMode.None;
        canvas.CompositingMode = CompositingMode.SourceCopy;
        using var fill = new SolidBrush(Color.FromArgb(255, mark.Color));
        canvas.FillRectangle(fill, Rectangle.FromLTRB((int)Math.Floor(left), (int)Math.Floor(top),
            (int)Math.Ceiling(right), (int)Math.Ceiling(bottom)));
    }

    private static void DrawArrow(Graphics canvas, PointF start, PointF end, Mark mark)
    {
        float dx = end.X - start.X, dy = end.Y - start.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length == 0)
            return;

        // Shrink the entire head and shaft on short drags, keeping the tip at the pointer.
        float head = Math.Min(4 * mark.Width + 4, length * 0.8f);
        float wing = Math.Max(1, head * 0.5f);
        float shaft = Math.Min(mark.Width / 2, wing * 0.45f);
        float ux = dx / length, uy = dy / length;
        PointF Offset(float back, float side) =>
            new(end.X - ux * back - uy * side, end.Y - uy * back + ux * side);

        using var brush = new SolidBrush(mark.Color);
        canvas.FillPolygon(brush, new PointF[]
        {
            end, Offset(head, wing), Offset(head, shaft), Offset(length, shaft),
            Offset(length, -shaft), Offset(head, -shaft), Offset(head, -wing)
        });
    }
}
