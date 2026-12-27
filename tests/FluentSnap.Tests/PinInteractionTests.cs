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
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
