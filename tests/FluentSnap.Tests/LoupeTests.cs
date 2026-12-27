using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using FluentSnap.Capture;

internal static class LoupeTests
{
    public static void Run()
    {
        var monitor = new Rectangle(380, 40, 820, 590);
        foreach (var screen in new[] { monitor, new Rectangle(0, 0, 320, 240), new Rectangle(0, 0, 1920, 1080) })
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 3f })
        foreach (int x in new[] { screen.Left, screen.Left + screen.Width / 2, screen.Right - 1 })
        foreach (int y in new[] { screen.Top, screen.Top + screen.Height / 2, screen.Bottom - 1 })
        {
            var cursor = new Point(x, y);
            var bounds = PixelLoupe.Bounds(cursor, screen, scale, Rectangle.Empty, Rectangle.Empty);
            Check(!bounds.IsEmpty && screen.Contains(bounds), "Loupe left the monitor or disappeared");
            Check(!bounds.Contains(cursor), "Loupe covers the cursor");
        }
        var selection = new Rectangle(682, 310, 350, 300);
        var hint = new Rectangle(389, 24, 300, 252);
        var lens = PixelLoupe.Bounds(new(681, 309), monitor, 1.25f, selection, hint);
        Check(!lens.IntersectsWith(hint) && !lens.IntersectsWith(selection), "Missed unobstructed placement");
        Console.WriteLine("PASS LoupePlacementAndDpi");

        using var frame = new Bitmap(1200, 630, PixelFormat.Format32bppRgb);
        using var output = new Bitmap(frame.Width, frame.Height);
        using var canvas = Graphics.FromImage(output);
        canvas.InterpolationMode = InterpolationMode.Bicubic;
        var target = Color.FromArgb(15, 129, 246);
        Check(PixelLoupe.Hex(target) == "#0F81F6", "Incorrect color format");
        foreach (var cursor in new Point[] { monitor.Location, new(1199, 629), new(813, 338) })
        foreach (float scale in new[] { 1, 1.25f, 2 })
        {
            frame.SetPixel(cursor.X, cursor.Y, target);
            int direction = cursor.X < monitor.Right - 1 ? 1 : -1;
            frame.SetPixel(cursor.X + direction, cursor.Y, Color.Yellow);
            var bounds = PixelLoupe.Bounds(cursor, monitor, scale, Rectangle.Empty, Rectangle.Empty);
            canvas.Clear(Color.Magenta);
            PixelLoupe.Draw(canvas, frame, cursor, new(-1920, -640), monitor, scale, Rectangle.Empty, Rectangle.Empty);
            int cell = bounds.Width / 19;
            int x = bounds.Left + bounds.Width / 2;
            int y = bounds.Top + 5 * cell + cell / 2;
            Check(output.GetPixel(x, y).ToArgb() == target.ToArgb(), "Center moved off the sampled pixel");
            Check(output.GetPixel(x + direction * cell, y - cell / 4).ToArgb() == Color.Yellow.ToArgb(),
                "Nearest-neighbor sample changed a neighboring color");
            Check(frame.GetPixel(cursor.X, cursor.Y).ToArgb() == target.ToArgb(), "Loupe modified the original");
            Check(output.GetPixel(cursor.X, cursor.Y).ToArgb() == Color.Magenta.ToArgb(), "Loupe painted over cursor");
            Check(canvas.InterpolationMode == InterpolationMode.Bicubic, "Loupe changed shared drawing state");
        }
        Console.WriteLine("PASS LoupeColorGridAndEdgeClipping");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
