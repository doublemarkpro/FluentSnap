using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using FluentSnap;
using FluentSnap.Capture;
using FluentSnap.Editing;
using FluentSnap.Pinning;
using Windows.Storage.Streams;

internal static class WindowCornerTests
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void Select(SelectionSession session, Rectangle area)
    {
        Point inside = new(area.Left + 30, area.Top + 30);
        session.Begin(inside);
        session.End(inside);
        Check(session.Area == area && session.Ready, "Window was not selected");
    }

    // Generate a composited frame independently from the export mask.
    static Bitmap Example(Rectangle area, int radius)
    {
        var frame = new Bitmap(area.Right + 32, area.Bottom + 32, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(frame);
        g.Clear(Color.MidnightBlue);
        g.FillRectangle(Brushes.Gold, area.Left, area.Top, area.Width / 2, area.Height / 2);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        if (radius == 0) g.FillRectangle(Brushes.WhiteSmoke, area);
        else g.FillRoundedRectangle(Brushes.WhiteSmoke, area, new Size(radius * 2, radius * 2));
        return frame;
    }

    internal static void Run()
    {
        Rectangle area = new(25, 12, 280, 172);
        foreach (var radius in new[] { 4, 8, 10, 12, 16, 24 })
        {
            using var frame = Example(area, radius);
            float scale = Math.Max(1, radius / 8f);
            using var session = new SelectionSession(frame, [area], windowOnly: true) { Scale = scale };
            Select(session, area);
            Check(session.CornerRadius == radius, $"Expected radius {radius}, got {session.CornerRadius}");
            var captured = session.Finish(CaptureAction.Copy, new Point(-1300, -40));
            using var image = captured.Image;
            Check(captured.ScreenBounds == new Rectangle(-1275, -28, 280, 172), "Window origin changed");
            CheckCorners(image, radius);
            Check(image.GetPixel(40, 40) == frame.GetPixel(area.X + 40, area.Y + 40), "Changed opaque center");
            Check(frame.GetPixel(area.X, area.Y).A == 255, "Edited frozen frame");
        }
        Console.WriteLine("PASS DetectRoundedWindowsAtMultipleDpis");

        using var rounded = Example(area, 8);
        using var automatic = new SelectionSession(rounded, [area]);
        Select(automatic, area);
        automatic.Nudge(1, 0, false);
        Check(automatic.CornerRadius == 0, "Auto rounding followed a moved region");
        automatic.Nudge(-1, 0, false);
        Check(automatic.CornerRadius == 8, "Lost original snapped shape");
        var button = new SelectionToolbar(automatic, new(0, 0, 960, 640)).Buttons.Single(b => b.Key == "Corners");
        SelectionToolbar.Apply(button, automatic);
        using (var square = automatic.Finish(CaptureAction.Copy, Point.Empty).Image)
            Check(automatic.CornerRadius == 0 && square.GetPixel(0, 0).A == 255, "Rectangular override failed");
        SelectionToolbar.Apply(button, automatic);
        Check(automatic.CornerRadius == 8, "Rounded override failed");
        using (var scroll = automatic.Finish(CaptureAction.Scroll, Point.Empty).Image)
            Check(scroll.GetPixel(0, 0).A == 255, "Scroll stitching received transparent corners");
        Console.WriteLine("PASS CornerToggleAndSelectionChanges");

        using var free = new SelectionSession(rounded, [area]);
        free.Begin(area.Location);
        free.End(new(area.Right, area.Bottom));
        Check(free.Area == area && free.CornerRadius == 0, "Manual crop acquired window corners");
        free.ToggleCorners();
        Check(free.CornerRadius == 8, "Manual rounding ignored");
        using var squareFrame = Example(area, 0);
        using var squareSession = new SelectionSession(squareFrame, [area]);
        Select(squareSession, area);
        Check(squareSession.CornerRadius == 0, "Square frame was cut");
        using var excluded = new SelectionSession(rounded, [area], squareWindows: new HashSet<Rectangle> { area });
        Select(excluded, area);
        Check(excluded.CornerRadius == 0, "Maximized or clipped frame was cut");
        Console.WriteLine("PASS KeepSquareManualAndMaximizedCaptures");

        automatic.Tool = MarkTool.Cover;
        automatic.Begin(new(area.Left + 45, area.Top + 45));
        automatic.End(area.Location);
        var edit = automatic.Finish(CaptureAction.Edit, Point.Empty);
        using var original = edit.Image;
        using var composed = MarkRenderer.Render(original, edit.Marks!, edit.CornerRadius);
        CheckCorners(composed, 8);
        Check(composed.GetPixel(10, 10) == automatic.Ink && original.GetPixel(10, 10) != automatic.Ink,
            "Editor cannot undo a cover");
        foreach (var action in new[] { CaptureAction.Pin, CaptureAction.Save, CaptureAction.Copy })
        {
            using var result = automatic.Finish(action, Point.Empty).Image;
            CheckCorners(result, 8);
            Check(result.GetPixel(10, 10) == automatic.Ink, "Lost cover on export");
        }
        Console.WriteLine("PASS PreserveRoundedCornersThroughMarksEditorAndPin");
    }

    static void CheckCorners(Bitmap image, int radius)
    {
        Check(image.PixelFormat == PixelFormat.Format32bppArgb, "Expected ARGB");
        foreach (int x in new[] { 0, image.Width - 1 })
        foreach (int y in new[] { 0, image.Height - 1 })
            Check(image.GetPixel(x, y).ToArgb() == 0, "Background remained under transparent pixels");
        Check(image.GetPixel(radius - 2, 0).A is > 0 and < 255 && image.GetPixel(radius, 0).A == 255,
            "Expected smooth edge");
        Check(PinLayout.CornerRadius(image) == radius, "Pinned shape disagrees with PNG");
    }

    // Local-only regression input. Place the sample on a larger frozen desktop,
    // as the real selector would see it. No desktop or clipboard access.
    internal static async Task VerifySampleAsync(string path, string output)
    {
        using var source = new Bitmap(path);
        var area = new Rectangle(new Point(16, 19), source.Size);
        using var frame = new Bitmap(area.Right + 16, area.Bottom + 19, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(frame)) g.DrawImageUnscaled(source, area.Location);
        using var session = new SelectionSession(frame, [area]);
        Select(session, area);
        int radius = session.CornerRadius;
        Check(radius > 0, "Rounded window not detected");
        using var image = session.Finish(CaptureAction.Copy, Point.Empty).Image;
        CheckCorners(image, radius);
        using var bytes = new InMemoryRandomAccessStream();
        var package = await ImageTransfer.CreateImagePackageAsync(image, bytes);
        using var copy = await ImageTransfer.ReadImagePackageAsync(package.GetView());
        CheckCorners(copy!, radius);
        int transparent = 0, partial = 0, opaque = 0;
        for (int y = 0; y < source.Height; ++y)
        for (int x = 0; x < source.Width; ++x)
        {
            Color pixel = copy!.GetPixel(x, y);
            if (pixel.A == 255)
            {
                Check(pixel == source.GetPixel(x, y), "Changed opaque pixel");
                opaque++;
            }
            else if (pixel.A == 0)
            {
                Check(pixel.ToArgb() == 0, "Hidden RGB leaked through PNG");
                transparent++;
            }
            else partial++;
        }
        using var file = File.Open(output, FileMode.CreateNew, FileAccess.Write);
        copy!.Save(file, ImageFormat.Png);
        Console.WriteLine($"PASS {image.Size} r={radius} transparent={transparent} partial={partial} unchanged={opaque}");
    }
}
