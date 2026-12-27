using System.Drawing;
using System.Windows.Forms;
using FluentSnap.Capture;
using FluentSnap.Editing;

internal static class CaptureInteractionTests
{
    internal static void Run()
    {
        using var frame = new Bitmap(960, 600);
        using (var g = Graphics.FromImage(frame)) g.Clear(Color.White);
        var front = new Rectangle(150, 130, 260, 175);
        var back = new Rectangle(5, 5, 820, 430);
        var inside = new Point(200, 160);
        using (var snap = new SelectionSession(frame, [front, back]))
        {
            snap.Update(new(15, 15));
            Check(snap.Area == back && !snap.Ready, "Preview did not follow hover");
            snap.Update(inside);
            Check(snap.Area == front && !snap.Ready, "Front window did not win");
            snap.Begin(inside);
            snap.End(new(201, 161));
            Check(snap.Ready && snap.Area == front, "Minor pointer shake lost the window");
            snap.ToggleSnap(inside);
            Check(snap.Area == front, "Changing snap must not lose an existing selection");
            Console.WriteLine("PASS AutoSnapAndClick");
        }
        using (var free = new SelectionSession(frame, [front, back]))
        {
            free.Begin(inside);
            free.Update(new(490, 355));
            Check(free.Marquee && free.Area == new Rectangle(200, 160, 290, 195), "Drag was snapped");
            free.End(new(201, 161));
            Check(free.Ready && free.Area.Size == new Size(1, 1), "Drag snapped back");
            Console.WriteLine("PASS FreeDragBeatsSnap");
        }
        using (var tiny = new SelectionSession(frame, [front, back]))
        {
            tiny.ToggleSnap(inside);
            tiny.Begin(inside);
            tiny.End(new(201, 161));
            Check(tiny.Area == new Rectangle(200, 160, 1, 1), "Cannot select a single pixel");
            tiny.Nudge(1, 0, true, true);
            tiny.Nudge(0, -1, true);
            Check(tiny.Area.Size == new Size(1, 1), "Lost last pixel");
            tiny.Nudge(-1, 0, true, true);
            tiny.Nudge(0, -1, true, true);
            tiny.Nudge(1, 0, true);
            tiny.Nudge(0, 1, true);
            tiny.Nudge(1, 0, false);
            Check(tiny.Area == new Rectangle(200, 159, 3, 3), "Independent edge movement failed");
            Console.WriteLine("PASS FourEdgePixelAdjustment");
        }
        using (var window = new SelectionSession(frame, [front, back], windowOnly: true))
        {
            window.ToggleSnap(inside);
            window.Begin(inside);
            window.End(new(20, 25));
            Check(window.Ready && window.Area == back, "Window mode lost its strict behavior");
            Console.WriteLine("PASS DedicatedWindowCapture");
        }
        var gesture = new CopyGesture();
        Check(!gesture.Press(inside, 10, out _), "First click copied");
        gesture.Release(inside);
        Check(!gesture.Press(inside, 10000, out _), "Stale click copied");
        gesture.Move(new(750, 190));
        gesture.Release(inside);
        Check(!gesture.Press(inside, 10020, out _), "Returning to the start of a drag armed a click");
        gesture.Release(inside);
        Check(!gesture.Press(new(400, 300), 10040, out _), "Distant clicks copied");
        gesture.Reset();
        Console.WriteLine("PASS DoubleClickRequiresTwoNearbyTaps");

        using var edit = new SelectionSession(frame, [front]);
        edit.Begin(inside);
        edit.End(inside);
        edit.Tool = MarkTool.Pen;
        edit.Begin(new(175, 190));
        edit.End(new(320, 190));
        Check(!gesture.Press(inside, 100, out _), "Copied before double click");
        edit.Begin(inside);
        var dot = edit.End(inside);
        gesture.Release(inside, dot);
        Check(gesture.Press(inside, 150, out var tap) && tap == dot && dot != null, "Pen double click missed");
        edit.DiscardTap(tap);
        using var copy = edit.Finish(CaptureAction.Copy, new(-100, 0)).Image;
        Check(copy.GetPixel(50, 30).ToArgb() == Color.White.ToArgb(), "Double click left a dot");
        Check(copy.GetPixel(50, 60).R > 200 && copy.GetPixel(50, 60).G < 100, "Lost the pen stroke");
        Console.WriteLine("PASS DoubleClickCopiesWithoutStrayPenDot");
        QuickPin(frame, front, inside);
    }

    private static void QuickPin(Bitmap frame, Rectangle area, Point point)
    {
        using var session = new SelectionSession(frame, [area]);
        var pin = new SelectionPinGesture(session);
        bool Space() => pin.Space(Keys.Space, false, MouseButtons.None, false);
        Check(!Space() && !pin.Press(point, null, false, 0), "Pinned before selection");
        session.Update(point);
        Check(!Space() && !pin.Press(point, null, false, 0), "Pinned a window hover");
        session.Begin(point);
        session.End(point);
        Check(Space(), "Space ignored a selected window");
        foreach (var key in new[] { Keys.Shift | Keys.Space, Keys.Control | Keys.Space, Keys.Alt | Keys.Space })
            Check(!pin.Space(key, false, MouseButtons.None, false), "Modified Space stole a shortcut");
        Check(!pin.Space(Keys.Space, true, MouseButtons.None, false) &&
              !pin.Space(Keys.Space, false, MouseButtons.Middle, false) &&
              !pin.Space(Keys.Space, false, MouseButtons.None, true) && !pin.Press(point, null, true, 0),
              "Repeated Space, another button or active text entry triggered pinning");

        session.Tool = MarkTool.Cover;
        session.Begin(point);
        Check(!Space() && !pin.Press(point, null, false, 0), "Pinned an unfinished annotation");
        session.End(new(point.X + 20, point.Y + 20));
        var bar = new SelectionToolbar(session, new(Point.Empty, frame.Size));
        bool Press() => pin.Press(point, bar, false, 100);
        bool Release() => pin.Release(point, bar, false, 175);
        Check(!Release() && !pin.Press(Point.Empty, bar, false, 100) && !Release(), "Pinned without valid press");
        Check(Press() && !pin.Release(new(point.X + 10, point.Y), bar, false, 175), "Missed final movement");
        Check(Press() && !pin.Release(point, bar, false, 1500), "Long press pinned");
        Check(Press() && !pin.Release(point, bar, true, 175), "Pinned after another action took over");
        Press();
        pin.Move(new(point.X, point.Y + 12), bar);
        Check(!Release(), "Returning to drag origin rearmed a middle click");
        Press();
        pin.Reset(); // Scroll wheel / capture loss.
        Check(!Release(), "Cancelled middle click still pinned");
        Check(pin.Press(area.Location, bar, false, 100) &&
              !pin.Release(new(area.Left - 1, area.Top), bar, false, 175), "Released outside selection");
        Check(Press() && pin.Release(new(point.X + 1, point.Y - 1), bar, false, 175) && !Release(),
              "Middle click must activate exactly once despite minor shake");
        var result = session.Finish(CaptureAction.Pin, new(-1000, -400));
        using var image = result.Image;
        Check(result.ScreenBounds.Location == new Point(area.X - 1000, area.Y - 400) &&
              image.GetPixel(point.X - area.X, point.Y - area.Y).ToArgb() == session.Ink.ToArgb(),
              "Quick pin lost the selection position or exposed a covered pixel");
        Console.WriteLine("PASS QuickPinRequiresUninterruptedClickOrPlainSpace");

        var screen = new Rectangle(Point.Empty, frame.Size);
        using var full = new SelectionSession(frame, [screen]) { Tool = MarkTool.Pen, Scale = 2 };
        full.Begin(point);
        full.End(point);
        var overlay = new SelectionToolbar(full, screen);
        var quick = new SelectionPinGesture(full);
        foreach (var panel in new[] { overlay.Main, overlay.Options })
        {
            var center = Point.Round(new PointF(panel.Left + panel.Width / 2, panel.Top + panel.Height / 2));
            Check(screen.Contains(center) && !quick.Press(center, overlay, false, 100), "Pinned through toolbar");
        }
        Check(quick.Press(point, overlay, false, 100) &&
              quick.Release(new(point.X + 5, point.Y), overlay, false, 130), "DPI click tolerance lost");
        Console.WriteLine("PASS QuickPinToolbarExclusionAndDpi");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
