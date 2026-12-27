using System.Drawing;
using System.Drawing.Drawing2D;
using FluentSnap.Editing;

namespace FluentSnap.Capture;

[Flags]
internal enum Edge { None = 0, Left = 1, Right = 2, Top = 4, Bottom = 8 }

// Frozen-frame coordinates keep marks attached to the pixels they cover, even
// after resizing or nudging. Only the final crop converts to local coordinates.
internal sealed class SelectionSession(Bitmap frame, List<Rectangle>? windows, bool windowOnly = false,
    IReadOnlySet<Rectangle>? squareWindows = null) : IDisposable
{
    private readonly List<Mark> _marks = [];
    private readonly Stack<Mark> _redo = [];
    private readonly List<PointF> _points = [];
    private Point? _start;
    private Rectangle _initial;
    private Edge _edge;
    private Bitmap? _composite;
    private Mark? _draft;
    private bool _marquee;
    private Rectangle _snapped;
    private int _detectedRadius;
    private int? _overrideRadius;

    private int DetectedRadius => !_marquee && Area == _snapped ? _detectedRadius : 0;
    internal bool CanRound => Math.Min(Area.Width, Area.Height) >= WindowCorners.MinimumSide;
    internal int CornerRadius => !CanRound ? 0 :
        Math.Min(_overrideRadius ?? DetectedRadius, Math.Min(Area.Width, Area.Height) / 2 - 1);

    internal void ToggleCorners()
    {
        if (!Ready || !CanRound || Dragging) return;
        _overrideRadius = CornerRadius > 0 ? 0 : DetectedRadius > 0 ? null : WindowCorners.DefaultRadius(Scale);
    }

    public Rectangle Area { get; private set; }
    public bool Ready { get; private set; }
    public bool CanSnap => windows is { Count: > 0 };
    public bool SnapWindows { get; private set; } = windows is { Count: > 0 };
    public bool Marquee => !Ready && _marquee;
    public bool Dragging => _start.HasValue;
    public bool Drawing => _points.Count > 0;
    public bool CanUndo => _marks.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public MarkTool? Tool { get; set; }
    public int ColorIndex { get; set; }
    public int WidthIndex { get; set; } = 1;
    public float Scale { get; set; } = 1;
    public float Width => (WidthIndex switch { 0 => 2f, 1 => 3f, _ => 5f }) * Scale;
    public Color Ink => MarkStyle.Colors[ColorIndex];

    public Edge EdgeAt(Point p)
    {
        if (!Ready) return Edge.None;
        int radius = (int)Math.Ceiling(5 * Scale);
        if (!Rectangle.Inflate(Area, radius + 1, radius + 1).Contains(p)) return Edge.None;
        int dx = Math.Min(radius, Area.Width / 3), dy = Math.Min(radius, Area.Height / 3);
        var x = Math.Abs(p.X - Area.Left) <= dx ? Edge.Left : Math.Abs(p.X - Area.Right) <= dx ? Edge.Right : Edge.None;
        var y = Math.Abs(p.Y - Area.Top) <= dy ? Edge.Top : Math.Abs(p.Y - Area.Bottom) <= dy ? Edge.Bottom : Edge.None;
        if (Tool != null && Area.Contains(p) && (x == Edge.None || y == Edge.None))
        {
            // Keep the tools usable right up to the edge, except at resize handles.
            if (x != Edge.None && Math.Abs(p.Y - Area.Top - Area.Height / 2) > radius) x = Edge.None;
            if (y != Edge.None && Math.Abs(p.X - Area.Left - Area.Width / 2) > radius) y = Edge.None;
        }
        return x | y;
    }

    // True asks the host to start inline text entry.
    public bool Begin(Point p)
    {
        if (!Ready)
        {
            Update(p);
            _marquee = false;
        }
        _edge = EdgeAt(p);
        if (Ready && _edge == Edge.None)
        {
            if (!Area.Contains(p)) return false;
            if (Tool == MarkTool.Text) return true;
            if (Tool.HasValue) _points.Add(p);
        }
        _start = p;
        _initial = Area;
        Update(p);
        return false;
    }

    public void Update(Point p)
    {
        if (!Ready)
        {
            if (windowOnly || _start == null)
            {
                Area = SnapWindows && windows != null ? Selection.WindowAt(windows, p) : Rectangle.Empty;
                if (Area != _snapped)
                {
                    _snapped = Area;
                    _detectedRadius = squareWindows?.Contains(Area) == true ? 0 : WindowCorners.Detect(frame, Area, Scale);
                }
                return;
            }
            // A small shake during a click should still select the original window.
            // Once the pointer starts a drag, never snap back over its last pixels.
            var origin = _start.Value;
            if (!_marquee && !_initial.IsEmpty &&
                Math.Max(Math.Abs(p.X - origin.X), Math.Abs(p.Y - origin.Y)) <= 2 * Scale)
                return;
            _marquee = true;
            Area = Selection.DragBounds(origin, p, frame.Size);
            return;
        }
        if (_start is not { } a) return;
        if (Drawing)
        {
            PointF point = new(Math.Clamp(p.X, Area.Left, Area.Right), Math.Clamp(p.Y, Area.Top, Area.Bottom));
            if (_points.Count == 2 && Tool != MarkTool.Pen) _points.RemoveAt(1);
            if (_points[^1] != point) _points.Add(point);
            _draft = new Mark(Tool!.Value, Ink, Width, _points.ToArray());
            return;
        }
        Adjust(_initial, p.X - a.X, p.Y - a.Y, _edge);
    }

    public void ToggleSnap(Point p)
    {
        if (windowOnly || Ready || Dragging || !CanSnap) return;
        SnapWindows = !SnapWindows;
        Update(p);
    }

    public Mark? End(Point p)
    {
        if (!Dragging) return null;
        Update(p);
        _start = null;
        // A freehand drag can end on exactly the same bounds as a window.
        if (_marquee) _snapped = Rectangle.Empty;
        _marquee = false;
        Ready = !Area.IsEmpty;
        Mark? added = null;
        if (_draft != null)
        {
            var a = _draft.Points[0];
            var b = _draft.Points[^1];
            bool valid = Tool switch
            {
                MarkTool.Pen => true,
                MarkTool.Arrow => a != b,
                _ => a.X != b.X && a.Y != b.Y
            };
            if (valid)
            {
                added = _draft;
                Add(added);
            }
            _points.Clear();
            _draft = null;
        }
        if (Area != _initial) ClearCache();
        return added;
    }

    public void DiscardTap(Mark? tap)
    {
        if (tap == null || _marks.Count == 0 || !ReferenceEquals(_marks[^1], tap)) return;
        _marks.RemoveAt(_marks.Count - 1);
        ClearCache();
    }

    public void Nudge(int dx, int dy, bool resize, bool leadingEdge = false)
    {
        if (!Ready || Dragging) return;
        Adjust(Area, dx, dy, !resize ? Edge.None : leadingEdge ? Edge.Left | Edge.Top : Edge.Right | Edge.Bottom);
        ClearCache();
    }

    private void Adjust(Rectangle original, int dx, int dy, Edge edges)
    {
        if (edges == Edge.None)
        {
            Area = new Rectangle(Math.Clamp(original.X + dx, 0, frame.Width - original.Width),
                Math.Clamp(original.Y + dy, 0, frame.Height - original.Height), original.Width, original.Height);
            return;
        }
        int l = original.Left, t = original.Top, r = original.Right, b = original.Bottom;
        if (edges.HasFlag(Edge.Left)) l = Math.Clamp(l + dx, 0, r - 1);
        if (edges.HasFlag(Edge.Top)) t = Math.Clamp(t + dy, 0, b - 1);
        if (edges.HasFlag(Edge.Right)) r = Math.Clamp(r + dx, l + 1, frame.Width);
        if (edges.HasFlag(Edge.Bottom)) b = Math.Clamp(b + dy, t + 1, frame.Height);
        Area = Rectangle.FromLTRB(l, t, r, b);
    }

    public void AddText(Point origin, string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            Add(new Mark(MarkTool.Text, Ink, Width, [origin], text));
    }

    private void Add(Mark mark)
    {
        _marks.Add(mark);
        _redo.Clear();
        ClearCache();
    }

    public void Undo()
    {
        if (!CanUndo || Dragging) return;
        _redo.Push(_marks[^1]);
        _marks.RemoveAt(_marks.Count - 1);
        ClearCache();
    }

    public void Redo()
    {
        if (Dragging || !_redo.TryPop(out var mark)) return;
        _marks.Add(mark);
        ClearCache();
    }

    private static Mark RelativeTo(Mark mark, Rectangle bounds) => mark with
    {
        Points = Array.ConvertAll(mark.Points, p => new PointF(p.X - bounds.X, p.Y - bounds.Y))
    };

    private Bitmap Composite()
    {
        if (_composite != null) return _composite;
        var source = frame.Clone(Area, frame.PixelFormat);
        if (_marks.Count == 0) return _composite = source;
        using (source)
            return _composite = MarkRenderer.Render(source, _marks.Select(m => RelativeTo(m, Area)));
    }

    public void DrawMarks(Graphics canvas)
    {
        if (!Ready || (_marks.Count == 0 && _draft == null)) return;
        var state = canvas.Save();
        if (CornerRadius > 0)
        {
            using var outline = Selection.RoundedOutline(Area, CornerRadius);
            canvas.SetClip(outline, CombineMode.Intersect);
        }
        else canvas.SetClip(Area, CombineMode.Intersect);
        if (Dragging && !Drawing)
        {
            // Keep existing marks visible while resizing without recomposing
            // a full-size bitmap for every single mouse move.
            if (_composite != null) canvas.DrawImageUnscaled(_composite, _initial.Location);
            canvas.Restore(state);
            return;
        }
        if (_marks.Count > 0) canvas.DrawImageUnscaled(Composite(), Area.Location);
        if (_draft is { Tool: MarkTool.Mosaic, Points.Length: > 1 } mosaic)
        {
            // Recompute only the rectangle under the pointer, never the entire desktop.
            var box = Selection.DragBounds(Point.Round(mosaic.Points[0]), Point.Round(mosaic.Points[^1]), frame.Size);
            box.Intersect(Area);
            if (box.Width > 0 && box.Height > 0)
            {
                var local = box;
                local.Offset(-Area.X, -Area.Y);
                using var source = Composite().Clone(local, frame.PixelFormat);
                canvas.TranslateTransform(box.X, box.Y);
                MarkRenderer.DrawPreview(canvas, source, new[] { RelativeTo(mosaic, box) });
            }
        }
        else if (_draft != null) MarkRenderer.Draw(canvas, _draft);
        canvas.Restore(state);
    }

    public CaptureResult Finish(CaptureAction action, Point desktopOrigin)
    {
        var bounds = Area;
        bounds.Offset(desktopOrigin);
        // Scrolling needs unmasked, rectangular source frames for stitching.
        int radius = action == CaptureAction.Scroll ? 0 : CornerRadius;
        if (radius != 0 || action is CaptureAction.Edit or CaptureAction.Scroll)
        {
            var marks = _marks.Select(m => RelativeTo(m, Area)).ToArray();
            var source = WindowCorners.Crop(frame, Area, radius, DetectedRadius > 0);
            if (action is CaptureAction.Edit or CaptureAction.Scroll)
                return new CaptureResult(source, bounds, action, marks, radius);
            if (marks.Length == 0) return new CaptureResult(source, bounds, action, CornerRadius: radius);
            using (source)
                return new CaptureResult(MarkRenderer.Render(source, marks, radius), bounds, action, CornerRadius: radius);
        }
        var result = Composite();
        _composite = null; // Ownership is transferred to the caller.
        return new CaptureResult(result, bounds, action);
    }

    private void ClearCache()
    {
        _composite?.Dispose();
        _composite = null;
    }

    public void Dispose() => ClearCache();
}
