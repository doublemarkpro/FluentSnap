using System.Drawing;
using System.Drawing.Imaging;
using FluentSnap.Capture;
using FluentSnap.Editing;

internal static class CaptureWorkflowTests
{
    public static void Run()
    {
        using var frame = new Bitmap(1280, 720, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(frame)) g.Clear(Color.AliceBlue);
        using var session = new SelectionSession(frame, null);
        Drag(session, new(170, 120), new(600, 320));
        foreach (var screen in new[] { new Rectangle(0, 0, 1280, 720), new Rectangle(100, 50, 540, 440) })
        foreach (float dpi in new[] { 1f, 1.25f, 1.5f, 2f })
        {
            session.Scale = dpi;
            var toolbar = new SelectionToolbar(session, screen);
            foreach (var key in new[] { "Ocr", "Scroll" })
            {
                var button = toolbar.Buttons.Single(b => b.Key == key);
                var r = button.Bounds;
                Check(((RectangleF)screen).Contains(r) && SelectionToolbar.Enabled(button, session), $"{key} unavailable");
                foreach (float fraction in new[] { 0.1f, 0.5f, 0.9f })
                {
                    var point = Point.Round(new PointF(r.X + r.Width * fraction, r.Y + r.Height / 2));
                    Check(toolbar.Contains(point) && toolbar.Hit(point) == button, $"{key} label or icon missed");
                }
            }
        }
        using var small = new SelectionSession(frame, null);
        Drag(small, new(20, 30), new(42, 70));
        var mini = new SelectionToolbar(small, new(Point.Empty, frame.Size));
        Check(!SelectionToolbar.Enabled(mini.Buttons.Single(b => b.Key == "Scroll"), small), "Tiny area allowed scrolling");
        Check(SelectionToolbar.Enabled(mini.Buttons.Single(b => b.Key == "Ocr"), small), "Tiny area disabled OCR");
        Check(SelectionToolbar.CanScroll(new(0, 0, 24, 48)) && SelectionToolbar.CanScroll(new(0, 0, 8000, 5000))
            && !SelectionToolbar.CanScroll(new(0, 0, 8001, 5000)) && !SelectionToolbar.CanScroll(new(0, 0, 24, 30001)),
            "Scroll toolbar limits disagree with the stitcher");
        Console.WriteLine("PASS CaptureWorkflowToolbarTargets");

        session.Tool = MarkTool.Cover;
        Drag(session, new(320, 230), new(240, 180));
        var origin = new Point(-1920, -240);
        var ocr = session.Finish(CaptureAction.Ocr, origin);
        using var flattened = ocr.Image;
        Check(ocr.Action == CaptureAction.Ocr && ocr.Marks == null, "OCR must receive a flattened image");
        Check(ocr.ScreenBounds == new Rectangle(-1750, -120, 430, 200), "Negative desktop coordinates lost");
        for (int y = 60; y < 110; y++)
        for (int x = 70; x < 150; x++)
            Check(flattened.GetPixel(x, y).ToArgb() == session.Ink.ToArgb(), "OCR exposed a covered pixel");
        Check(flattened.GetPixel(69, 60).ToArgb() == Color.AliceBlue.ToArgb(), "Cover escaped its bounds");

        var scroll = session.Finish(CaptureAction.Scroll, origin);
        using var source = scroll.Image;
        Check(scroll.Action == CaptureAction.Scroll && scroll.ScreenBounds == ocr.ScreenBounds,
            "Scroll action or bounds changed");
        Check(source.GetPixel(90, 80).ToArgb() == Color.AliceBlue.ToArgb(), "Scroll matching needs original pixels");
        var marks = scroll.Marks ?? throw new InvalidOperationException("Scroll lost editable marks");
        Check(marks.Length == 1 && marks[0].Tool == MarkTool.Cover, "Missing editable cover");
        using var stitcher = new ScrollStitcher(source);
        using var stitched = stitcher.Render();
        using var exported = MarkRenderer.Render(stitched, marks);
        Check(exported.GetPixel(70, 60).ToArgb() == session.Ink.ToArgb()
            && exported.GetPixel(149, 109).ToArgb() == session.Ink.ToArgb(), "Edited scroll cover was offset");
        Console.WriteLine("PASS CaptureWorkflowOcrAndScrollCover");

        foreach (var screen in new[] { new Rectangle(0, 0, 1920, 1080), new Rectangle(-1600, -360, 1600, 900) })
        foreach (float dpi in new[] { 1f, 1.25f, 1.5f, 2f })
        {
            var left = new Rectangle(screen.Left, screen.Bottom - 320, 500, 320);
            var right = new Rectangle(screen.Right - 500, screen.Top, 500, 320);
            var wide = new Rectangle(screen.Left, screen.Top, screen.Width, 400);
            foreach (var area in new[] { left, right, wide, screen })
            {
                var panel = ScrollWindow.Place(area, screen, dpi);
                Check(screen.Contains(panel.Bounds) && panel.Scale > 0 && panel.Scale <= dpi, "Controller left monitor");
                if (area != screen) Check(!panel.Bounds.IntersectsWith(area), "Unnecessary overlap with capture");
                Check(panel.Vertical == (area == left || area == right), "Unexpected controller orientation");
            }
        }
        var tiny = new Rectangle(-480, 0, 480, 270);
        var compact = ScrollWindow.Place(tiny, tiny, 2);
        Check(tiny.Contains(compact.Bounds) && !compact.Vertical && compact.Scale < 2, "Compact layout clipped");
        Console.WriteLine("PASS ScrollWindowPlacement");
    }

    private static void Drag(SelectionSession session, Point from, Point to)
    {
        session.Begin(from);
        session.Update(to);
        session.End(to);
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
