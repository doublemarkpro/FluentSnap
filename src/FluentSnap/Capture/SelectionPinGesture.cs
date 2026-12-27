using System.Drawing;
using System.Windows.Forms;

namespace FluentSnap.Capture;

// A middle click is tentative until release. Returning after a drag, wheel
// movement or loss of capture must never turn it back into a click.
internal sealed class SelectionPinGesture(SelectionSession session)
{
    private Point? _origin;
    private long _when;

    private bool Available(bool busy) => session.Ready && !session.Dragging && !busy;

    internal bool Space(Keys key, bool repeat, MouseButtons buttons, bool busy) =>
        key == Keys.Space && !repeat && buttons == MouseButtons.None && Available(busy);

    private bool Inside(Point p, SelectionToolbar? toolbar) =>
        session.Area.Contains(p) && toolbar?.Contains(p) != true;

    internal bool Press(Point p, SelectionToolbar? toolbar, bool busy, long now)
    {
        Reset();
        if (!Available(busy) || !Inside(p, toolbar)) return false;
        _origin = p;
        _when = now;
        return true;
    }

    internal void Move(Point p, SelectionToolbar? toolbar)
    {
        if (_origin is not { } start) return;
        float tolerance = 3 * session.Scale;
        if (Math.Abs(p.X - start.X) > tolerance || Math.Abs(p.Y - start.Y) > tolerance || !Inside(p, toolbar))
            Reset();
    }

    internal bool Release(Point p, SelectionToolbar? toolbar, bool busy, long now)
    {
        Move(p, toolbar);
        bool click = _origin != null && Available(busy) && now - _when <= 600;
        Reset();
        return click;
    }

    internal void Reset() => _origin = null;
}
