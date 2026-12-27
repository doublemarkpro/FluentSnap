using System.Drawing;
using FluentSnap.Pinning;

internal static class PinInteractionTests
{
    public static void Run()
    {
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 1.75f, 2f, 2.25f })
        for (int width = 40; width <= 640; width++)
        {
            var bar = PinChrome.Bar(new Size(width, 220), scale);
            var (pin, opacity) = PinChrome.StatusButtons(bar);
            if (pin.IsEmpty)
            {
                Check(opacity.IsEmpty && width < 440, "Missing pin status on a wide image");
                continue;
            }
            Check(pin.Left > 0 && pin.Right == opacity.Left && opacity.Right < bar.Left, "Overlapping pin actions");
            Check(PinChrome.HitTest(bar, new Point(pin.Right - 1, pin.Top)) == PinAction.TopMost, "Missing pin button");
            Check(PinChrome.HitTest(bar, new Point(opacity.Left, opacity.Top)) == PinAction.Opacity, "Missing opacity selector");
            Check(PinChrome.HitTest(bar, new Point(opacity.Right, opacity.Top)) == PinAction.None, "Drag gap swallowed");
            Check(PinChrome.HitTest(bar, new Point(pin.Left, pin.Bottom)) == PinAction.None, "Image cannot be dragged");
        }
        Console.WriteLine("PASS PinStatusControlsFollowDpi");

        using var image = new Bitmap(478, 298);
        using var preview = new Bitmap(480, 300);
        using var graphics = Graphics.FromImage(preview);
        var full = PinChrome.Bar(preview.Size, 1.5f);
        var status = PinChrome.StatusButtons(full);
        PinChrome.Draw(graphics, image, preview.Size, true, full, PinAction.None, 1.5f, null);
        var selected = preview.GetPixel(status.Pin.Left + 10, status.Pin.Top + 10);
        PinChrome.Draw(graphics, image, preview.Size, false, full, PinAction.None, 1.5f, null, 60);
        Check(preview.GetPixel(status.Pin.Left + 10, status.Pin.Top + 10) != selected, "Pin state isn't visible");
        Check(image.GetPixel(status.Pin.Left + 10, status.Pin.Top + 10).A == 0, "Controls changed the source image");
        Console.WriteLine("PASS PinStateIsVisibleOnlyInPreview");
        PartialPaint();
        LargePaint();
    }

    private static void PartialPaint()
    {
        using var image = new Bitmap(478, 298);
        image.SetPixel(270, 80, Color.DarkOrchid);
        using var surface = new Bitmap(480, 300);
        using var target = Graphics.FromImage(surface);
        target.Clear(Color.Crimson);
        var dirty = new Rectangle(256, 60, 48, 36);
        PinChrome.Paint(target, dirty, image, surface.Size, true, Rectangle.Empty, PinAction.None, 1, null, 60);
        Check(surface.GetPixel(271, 81).ToArgb() == Color.DarkOrchid.ToArgb(), "Dirty buffer offset shifted the image");
        Check(surface.GetPixel(257, 62).ToArgb() == Color.White.ToArgb(), "Missing alpha backdrop");
        Check(surface.GetPixel(255, 60).ToArgb() == Color.Crimson.ToArgb(), "Dirty paint overwrote a clean pixel");
        Check(!PinChrome.Bands(Rectangle.Empty).Any(), "Empty paint allocated a buffer");
        Console.WriteLine("PASS PinBufferedPartialPaint");
    }

    private static void LargePaint()
    {
        Rectangle crop = new(114, 21, 1440, 30000);
        int y = crop.Top;
        foreach (var band in PinChrome.Bands(crop))
        {
            Check(band.Top == y && band.Left == crop.Left && band.Width == crop.Width, "Gaps between pin bands");
            Check(band.Width * band.Height <= PinChrome.BufferPixels, "Oversized pin buffer");
            y = band.Bottom;
        }
        Check(y == crop.Bottom, "Missing bottom of pin");
        using var image = new Bitmap(899, 649);
        using (var g = Graphics.FromImage(image))
        {
            g.Clear(Color.DarkBlue);
            for (int i = 0; i < image.Height; i += 3) g.DrawLine(Pens.Gold, 0, i, image.Width, i);
        }
        using var output = new Bitmap(1800, 1300);
        using var expected = new Bitmap(output.Width, output.Height);
        using var target = Graphics.FromImage(output);
        using var reference = Graphics.FromImage(expected);
        var full = new Rectangle(Point.Empty, output.Size);
        PinChrome.Paint(target, full, image, output.Size, true, Rectangle.Empty, PinAction.None, 1, null, 100);
        PinChrome.Draw(reference, image, output.Size, true, Rectangle.Empty, PinAction.None, 1, null);
        int seam = PinChrome.Bands(full).First().Bottom;
        for (int row = seam - 4; row <= seam + 4; row++)
        foreach (int x in new[] { 0, 1, 700, 1798, 1799 })
            Check(output.GetPixel(x, row).ToArgb() == expected.GetPixel(x, row).ToArgb(), "Scaled pin has a seam");
        Console.WriteLine("PASS PinBoundedBuffersAndScaledSeams");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
