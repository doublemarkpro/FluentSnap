using System.Drawing;
using System.Drawing.Drawing2D;

namespace FluentSnap.Editing;

// Both toolbars use the same 24-unit outline artwork, with round terminals and consistent optical margins.
internal static class ToolIcons
{
    public static void Draw(Graphics g, string key, RectangleF bounds, Color color)
    {
        var state = g.Save();
        try
        {
            float side = Math.Min(bounds.Width, bounds.Height);
            g.TranslateTransform(bounds.X + (bounds.Width - side) / 2, bounds.Y + (bounds.Height - side) / 2);
            g.ScaleTransform(side / 24f, side / 24f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            using var pen = new Pen(color, 1.9f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            using var brush = new SolidBrush(color);
            void Lines(params PointF[] points) => g.DrawLines(pen, points);
            void Box(float x, float y, float w, float h, float r = 2) =>
                g.DrawRoundedRectangle(pen, new RectangleF(x, y, w, h), new SizeF(r, r));
            switch (key)
            {
                case "Region":
                    Lines(new(2, 8), new(2, 4), new(6, 4));
                    Lines(new(18, 4), new(22, 4), new(22, 8));
                    Lines(new(2, 16), new(2, 20), new(6, 20));
                    Lines(new(18, 20), new(22, 20), new(22, 16));
                    Lines(new(10, 4), new(14, 4));
                    Lines(new(10, 20), new(14, 20));
                    Lines(new(2, 11), new(2, 13));
                    Lines(new(22, 11), new(22, 13));
                    break;
                case "Window":
                    Box(2, 4, 20, 16);
                    Lines(new(2, 9), new(22, 9));
                    break;
                case "FullScreen":
                    Box(2, 3, 20, 14);
                    Lines(new(12, 17), new(12, 21));
                    Lines(new(7, 21), new(17, 21));
                    break;
                case "Arrow":
                    Lines(new(4, 20), new(19.5f, 4.5f));
                    Lines(new(9, 4.5f), new(19.5f, 4.5f), new(19.5f, 15));
                    break;
                case "Rectangle": Box(2.5f, 4.5f, 19, 15); break;
                case "Corners":
                    Lines(new(4, 20), new(4, 13));
                    g.DrawArc(pen, 4, 4, 18, 18, 180, 90);
                    Lines(new(13, 4), new(20, 4));
                    Lines(new(4, 7), new(4, 4), new(7, 4));
                    g.FillEllipse(brush, 12, 12, 3.5f, 3.5f);
                    break;
                case "Ellipse": g.DrawEllipse(pen, 2.5f, 4, 19, 16); break;
                case "Pen":
                    Lines(new(3, 21), new(4.5f, 15.5f), new(16.5f, 3.5f), new(18.5f, 3), new(21, 5.5f),
                          new(20.5f, 7.5f), new(8.5f, 19.5f), new(3, 21));
                    Lines(new(14.5f, 5.5f), new(18.5f, 9.5f));
                    break;
                case "Edit":
                    Lines(new(11, 4), new(3, 4), new(3, 21), new(20, 21), new(20, 13));
                    Lines(new(8.5f, 15.5f), new(9, 12), new(18.5f, 2.5f), new(21.5f, 5.5f), new(12, 15), new(8.5f, 15.5f));
                    break;
                case "Mosaic":
                    for (int row = 0; row < 3; row++)
                    for (int col = 0; col < 3; col++)
                    {
                        var cell = new RectangleF(3 + col * 6.5f, 3 + row * 6.5f, 5, 5);
                        if ((row + col) % 2 == 0) g.FillRectangle(brush, cell);
                        else
                        {
                            using var half = new SolidBrush(Color.FromArgb(color.A * 4 / 10, color));
                            g.FillRectangle(half, cell);
                        }
                    }
                    break;
                case "Cover":
                    Box(2.5f, 4.5f, 19, 15);
                    g.FillRoundedRectangle(brush, new RectangleF(5.5f, 7.5f, 13, 9), new SizeF(1, 1));
                    break;
                case "Text":
                    Lines(new(4, 7), new(4, 4), new(20, 4), new(20, 7));
                    Lines(new(12, 4), new(12, 20));
                    Lines(new(8, 20), new(16, 20));
                    break;
                case "Ocr":
                    Lines(new(2, 8), new(2, 3), new(7, 3));
                    Lines(new(17, 3), new(22, 3), new(22, 8));
                    Lines(new(2, 16), new(2, 21), new(7, 21));
                    Lines(new(17, 21), new(22, 21), new(22, 16));
                    Lines(new(7, 8), new(17, 8));
                    Lines(new(12, 8), new(12, 17));
                    Lines(new(9, 17), new(15, 17));
                    break;
                case "Scroll":
                    Box(4, 2, 16, 20, 2.5f);
                    Lines(new(8, 6), new(16, 6));
                    Lines(new(12, 9.5f), new(12, 17.5f));
                    Lines(new(8.5f, 14), new(12, 17.5f), new(15.5f, 14));
                    break;
                case "Undo":
                case "Redo":
                    if (key == "Redo") { g.TranslateTransform(24, 0); g.ScaleTransform(-1, 1); }
                    Lines(new(8.5f, 4), new(3, 9.5f), new(8.5f, 15));
                    Lines(new(3.5f, 9.5f), new(15, 9.5f));
                    g.DrawArc(pen, 10, 9.5f, 10, 10, -90, 180);
                    Lines(new(15, 19.5f), new(11.5f, 19.5f));
                    break;
                case "Pin":
                    g.TranslateTransform(12, 12);
                    g.RotateTransform(40);
                    g.TranslateTransform(-12, -12);
                    Lines(new(6, 3), new(18, 3));
                    Lines(new(8, 3), new(8, 10), new(4.8f, 13), new(4.8f, 14), new(19.2f, 14),
                          new(19.2f, 13), new(16, 10), new(16, 3));
                    Lines(new(12, 14), new(12, 22));
                    break;
                case "Save":
                    Lines(new(12, 3), new(12, 15));
                    Lines(new(6.5f, 10), new(12, 15.5f), new(17.5f, 10));
                    Lines(new(3, 15), new(3, 20.5f), new(21, 20.5f), new(21, 15));
                    break;
                case "Copy":
                    Box(8, 8, 13, 13);
                    Lines(new(4.5f, 16), new(3, 16), new(3, 3), new(16, 3), new(16, 4.5f));
                    break;
                case "Cancel":
                    Lines(new(5, 5), new(19, 19));
                    Lines(new(5, 19), new(19, 5));
                    break;
                case "Done":
                    pen.Width = 2.5f;
                    Lines(new(3.5f, 12), new(9.5f, 18), new(21, 6));
                    break;
                case "Move":
                    Lines(new(12, 2), new(12, 22));
                    Lines(new(2, 12), new(22, 12));
                    Lines(new(9, 5), new(12, 2), new(15, 5));
                    Lines(new(9, 19), new(12, 22), new(15, 19));
                    Lines(new(5, 9), new(2, 12), new(5, 15));
                    Lines(new(19, 9), new(22, 12), new(19, 15));
                    break;
            }
        }
        finally { g.Restore(state); }
    }
}
