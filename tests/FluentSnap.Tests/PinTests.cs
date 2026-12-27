using System.Drawing;
using FluentSnap.Capture;
using FluentSnap.Pinning;

internal static class PinTests
{
    public static void Run()
    {
        SelectionKeepsOriginalPixels();
        LargeOrOffscreenPinIsReachable();
        ZoomKeepsPixelUnderCursor();
        ZoomHasSafeLimits();
        HoverControlsFollowDpi();
        RoundedPinsFollowZoom();
        RoundedOutlinePreservesAlpha();
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void SelectionKeepsOriginalPixels()
    {
        Rectangle monitor = new(-1920, -270, 1920, 1040);
        Rectangle selection = new(-1177, -206, 465, 129);
        var initial = PinLayout.Initial(selection.Size, selection, monitor);
        Check(initial.Bounds == selection && initial.Zoom == 1, "The pin changed size or position on a negative monitor");
        Console.WriteLine($"PASS {nameof(SelectionKeepsOriginalPixels)}");
    }

    private static void LargeOrOffscreenPinIsReachable()
    {
        Rectangle monitor = new(-1920, -270, 1920, 1040);
        var initial = PinLayout.Initial(new Size(4000, 2000), null, monitor);
        Check(initial.Bounds == new Rectangle(-1728, -134, 1536, 768), "Large pin lost its aspect ratio or centering");
        Rectangle lost = new(1900, 0, 32, 56);
        var moved = PinLayout.Initial(lost.Size, lost, monitor);
        Check(monitor.Contains(moved.Bounds) && moved.Zoom == 1, "Offscreen pin failed to return to a visible screen");
        Console.WriteLine($"PASS {nameof(LargeOrOffscreenPinIsReachable)}");
    }

    private static void ZoomKeepsPixelUnderCursor()
    {
        Rectangle start = new(-1400, 50, 200, 100);
        Point anchor = new(-1320, 70);
        var zoomed = PinLayout.ZoomAt(start, start.Size, 2.5, anchor);
        Check(zoomed == new Rectangle(-1520, 20, 500, 250), "Zoom missed the cursor");
        Check(PinLayout.ZoomAt(zoomed, start.Size, 1, anchor) == start, "Round trip drifted");
        Console.WriteLine($"PASS {nameof(ZoomKeepsPixelUnderCursor)}");
    }

    private static void ZoomHasSafeLimits()
    {
        Size line = new(1, 4000);
        var zoom = PinLayout.WheelZoom(line, 1, -120000);
        var thin = PinLayout.ZoomAt(new Rectangle(Point.Empty, line), line, zoom, Point.Empty);
        Check(thin.Size == new Size(1, 32), "A thin pin disappeared at minimum zoom");
        Check(PinLayout.WheelZoom(line, 1, 120000) * line.Height <= 16380, "Pin exceeded the window size limit");
        Size desktop = new(3840, 2160);
        double maximum = PinLayout.WheelZoom(desktop, 1, 120000);
        Check(maximum >= 1 && desktop.Width * desktop.Height * maximum * maximum <= 16_777_217,
            "Large zoom allocated an oversized compositor surface");
        Console.WriteLine($"PASS {nameof(ZoomHasSafeLimits)}");
    }

    private static void HoverControlsFollowDpi()
    {
        using var preview = new Bitmap(480, 200);
        using var graphics = Graphics.FromImage(preview);
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
        {
            var bar = PinChrome.Bar(preview.Size, scale);
            PinChrome.DrawBar(graphics, bar, PinAction.Close);
            Check(PinChrome.HitTest(bar, new Point(bar.Left, bar.Top)) == PinAction.Copy, "Missing copy target");
            Check(PinChrome.HitTest(bar, new Point(bar.Left + bar.Width / 2, bar.Top)) == PinAction.More, "Missing menu target");
            Check(PinChrome.HitTest(bar, new Point(bar.Right - 1, bar.Bottom - 1)) == PinAction.Close, "Missing close target");
            Check(PinChrome.HitTest(bar, new Point(bar.Right, bar.Top)) == PinAction.None, "Hit outside toolbar");
            Check(PinChrome.Bar(new Size(40, 30), scale).IsEmpty, "Tiny pin obscured by toolbar");
        }
        var compact = PinChrome.Bar(new Size(100, 80), 1.5f);
        Check(PinChrome.HitTest(compact, new Point(compact.Left, compact.Top)) == PinAction.More,
            "Small high-DPI pins must keep the menu");
        using var original = new Bitmap(preview.Width - 2, preview.Height - 2);
        original.SetPixel(0, 0, Color.DarkOrchid);
        PinChrome.Draw(graphics, original, preview.Size, true, PinChrome.Bar(preview.Size, 1.5f), PinAction.Copy, 1.5f, null);
        Check(preview.GetPixel(1, 1).ToArgb() == Color.DarkOrchid.ToArgb(), "Border covered the first pixel");
        Check(original.GetPixel(original.Width - 24, 20).A == 0, "Hover controls modified the source image");
        Console.WriteLine($"PASS {nameof(HoverControlsFollowDpi)}");
    }

    private static void RoundedPinsFollowZoom()
    {
        using var image = new Bitmap(127, 103);
        Check(PinLayout.CornerRadius(image) == 0, "Blank transparent image detected as rounded");
        for (int radius = 4; radius <= 48; radius++)
        {
            using (var canvas = Graphics.FromImage(image)) canvas.Clear(Color.Black);
            Check(PinLayout.CornerRadius(image) == 0, "Opaque pin detected as rounded");
            WindowCorners.Apply(image, radius);
            Check(PinLayout.CornerRadius(image) == radius, $"Incorrect radius for a {radius}px window");
            foreach (double zoom in new[] { 0.5, 1, 2.5 })
            {
                var client = new Size((int)Math.Round(image.Width * zoom) + 2, (int)Math.Round(image.Height * zoom) + 2);
                var shape = PinLayout.RoundedRegion(client, image.Size, radius);
                using var region = shape.Clip;
                Check(Math.Abs(shape.Corner - (radius * zoom + 1)) <= 1, "Outline lost its scale");
                Check(!region.IsVisible(0, 0) && !region.IsVisible(client.Width - 1, client.Height - 1) &&
                    !region.IsVisible(0, client.Height - 1) && !region.IsVisible(client.Width - 1, 0),
                    $"Rectangular corner visible on {radius}px pin at {zoom}x");
                Check(region.IsVisible(client.Width / 2, 0) && region.IsVisible(0, client.Height / 2),
                    "Pin border outside its window region");
            }
            image.SetPixel(image.Width - 1, 0, Color.Black);
            Check(PinLayout.CornerRadius(image) == 0, "Unrelated PNG transparency changed the window shape");
        }
        Console.WriteLine($"PASS {nameof(RoundedPinsFollowZoom)}");
    }

    private static void RoundedOutlinePreservesAlpha()
    {
        using var image = new Bitmap(120, 80);
        using (var canvas = Graphics.FromImage(image)) canvas.Clear(Color.Black);
        WindowCorners.Apply(image, 8);
        var edge = image.GetPixel(2, 2);
        using var preview = new Bitmap(122, 82);
        using var graphics = Graphics.FromImage(preview);
        var shape = PinLayout.RoundedRegion(preview.Size, image.Size, PinLayout.CornerRadius(image));
        using var region = shape.Clip;
        graphics.SetClip(region, System.Drawing.Drawing2D.CombineMode.Replace);
        PinChrome.Draw(graphics, image, preview.Size, true, Rectangle.Empty, PinAction.None, 1, null, 100, shape.Corner);
        Check(preview.GetPixel(0, 0).A == 0 && preview.GetPixel(3, 3) is { A: 255, R: < 30 },
            "White fringe outside a dark window");
        Check(image.GetPixel(0, 0).A == 0 && image.GetPixel(2, 2) == edge && edge.A is > 0 and < 255,
            "Pin frame was baked into the exported image");
        Console.WriteLine($"PASS {nameof(RoundedOutlinePreservesAlpha)}");
    }
}
