using System.Drawing;
using System.Drawing.Imaging;
using FluentSnap.Capture;
using FluentSnap.Editing;

internal static class OverlayTests
{
    public static void Run()
    {
        using var frame = new Bitmap(960, 640, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(frame)) g.Clear(Color.White);
        using var session = new SelectionSession(frame, null);
        Drag(session, new(400, 300), new(100, 120));
        Check(session.Ready && session.Area == new Rectangle(100, 120, 300, 180), "Selection was not retained");
        Drag(session, new(140, 200), new(80, 130));
        Drag(session, new(40, 50), new(35, 30));
        session.Nudge(1, 0, false);
        session.Nudge(0, 1, true);
        Check(session.Area == new Rectangle(36, 30, 305, 201), "Move / resize / nudge failed");
        Console.WriteLine("PASS SelectionGestures");

        Select(session, "Cover");
        Select(session, "Color", 1);
        Drag(session, new(150, 80), new(90, 140));
        Select(session, "Undo");
        Check(!session.CanUndo && session.CanRedo, "Undo failed");
        Select(session, "Redo");
        Select(session, "Mosaic");
        Select(session, "Width", 2);
        session.Begin(new(95, 90));
        session.Update(new(140, 130));
        using var view = new Bitmap(frame.Width, frame.Height);
        using (var canvas = Graphics.FromImage(view))
        {
            canvas.DrawImageUnscaled(frame, Point.Empty);
            session.DrawMarks(canvas);
        }
        var pixel = view.GetPixel(120, 110);
        Check(pixel.R > 245 && pixel.G is > 170 and < 195 && pixel.B < 30, "Live mosaic ignored previous cover");
        session.End(new(140, 130));
        Select(session, "Text");
        Check(session.Begin(new(160, 150)), "No inline text request");
        session.AddText(new(160, 150), "ABC");
        session.Nudge(1, 1, false);
        var capture = session.Finish(CaptureAction.Pin, new(-1000, -300));
        using var final = capture.Image;
        Check(capture.ScreenBounds == new Rectangle(-963, -269, 305, 201), "Pin does not match original bounds");
        Check(capture.Action == CaptureAction.Pin && final.Size == session.Area.Size, "Incorrect action or size");
        Check(final.GetPixel(53, 49).ToArgb() == MarkStyle.Colors[1].ToArgb(), "Crop moved the cover relative to the source");
        Check(frame.GetPixel(90, 80).ToArgb() == Color.White.ToArgb(), "Changed the frozen desktop");
        Console.WriteLine("PASS OverlayToolbarCommandsAndPin");

        var editable = session.Finish(CaptureAction.Edit, Point.Empty);
        using var original = editable.Image;
        Check(editable.Marks?.Length == 3 && original.GetPixel(53, 49) == Color.FromArgb(255, 255, 255),
            "Editor received flattened marks");
        using var composite = MarkRenderer.Render(original, editable.Marks!);
        Check(composite.GetPixel(53, 49) == final.GetPixel(53, 49), "Editor coordinates changed");
        Console.WriteLine("PASS EditingPreservesMarks");

        using var window = new SelectionSession(frame, [new Rectangle(900, 560, 60, 80)]);
        window.Update(new(950, 600));
        Check(!window.Ready && window.Area.Width == 60, "Window hover must not finalize");
        Drag(window, new(950, 600), new(950, 600));
        Check(window.Ready, "Click did not lock the window");
        ValidateLayout(window);
        Console.WriteLine("PASS WindowAndToolbarDpi");
    }

    private static void ValidateLayout(SelectionSession session)
    {
        foreach (var monitor in new Rectangle[] { new(0, 0, 960, 640), new(480, 0, 480, 640) })
        foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f })
        {
            session.Scale = scale;
            session.Tool = MarkTool.Arrow;
            var bar = new SelectionToolbar(session, monitor);
            Check(((RectangleF)monitor).Contains(bar.Main) && ((RectangleF)monitor).Contains(bar.Options), "Toolbar cut off");
            Check(!bar.Main.IntersectsWith(bar.Options), "Panels overlap");
            foreach (var item in bar.Buttons)
                Check(bar.Hit(Center(item.Bounds)) == item, $"Wrong hit target for {item.Key}");
            var tip = bar.Buttons.Single(b => b.Key == "Pin").Hint;
            Check(tip.Contains("中键") && tip.Contains("空格") && tip.Contains("Ctrl+P"), "Pin shortcuts missing");
            session.ColorIndex = 6;
            using var sample = new Bitmap(960, 640);
            using (var g = Graphics.FromImage(sample))
            {
                using var font = new Font("Microsoft YaHei UI", 12 * scale, GraphicsUnit.Pixel);
                var (text, box) = bar.SelectionHint(g, font, session, false);
                Check(!box.IsEmpty && ((RectangleF)monitor).Contains(box) && !bar.Main.IntersectsWith(box) &&
                      !bar.Options.IntersectsWith(box), "Selection hint clipped or covered the toolbar");
                Check(text.Contains("双击复制") && text.Contains("中键 / 空格贴图"), "Selection hint lost shortcuts");
                Check(!bar.SelectionHint(g, font, session, true).Text.Contains("空格"), "Misleading text entry hint");
                bar.Draw(g, session, null, false);
            }
            var swatch = Center(bar.Buttons.Single(b => b.Key == "Color" && b.Index == 0).Bounds);
            Check(sample.GetPixel(swatch.X, swatch.Y).ToArgb() == MarkStyle.Colors[0].ToArgb(), "Swatch off center");
        }
    }

    private static void Select(SelectionSession session, string key, int index = -1)
    {
        var bar = new SelectionToolbar(session, new(0, 0, 960, 640));
        var button = bar.Buttons.Single(b => b.Key == key && b.Index == index);
        var hit = bar.Hit(Center(button.Bounds));
        Check(hit == button && SelectionToolbar.Enabled(button, session), $"Disabled button {key}");
        SelectionToolbar.Apply(button, session);
    }

    private static Point Center(RectangleF area) =>
        Point.Round(new PointF(area.Left + area.Width / 2, area.Top + area.Height / 2));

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
