using System.Drawing;
using System.Windows.Forms;

namespace FluentSnap.Editing;

// WinUI and the native overlay send different double-click events, especially
// after a pointer capture or a new inline text box. Track the same two presses
// in physical pixels using the user's Windows timing and distance preferences.
internal sealed class CopyGesture
{
    private readonly int _timeout = SystemInformation.DoubleClickTime;
    private readonly Size _area = SystemInformation.DoubleClickSize;
    private Point _start;
    private long _when;
    private bool _down, _armed;
    private Mark? _tap;
    public bool HasTentativeMark => _tap != null;

    public void Reset()
    {
        _down = _armed = false;
        _tap = null;
    }

    private bool Near(Point p) => Math.Abs(p.X - _start.X) <= _area.Width / 2 &&
                                  Math.Abs(p.Y - _start.Y) <= _area.Height / 2;

    public bool Press(Point p, out Mark? tap) => Press(p, Environment.TickCount64, out tap);

    internal bool Press(Point p, long now, out Mark? tap)
    {
        bool copy = _armed && now - _when <= _timeout && Near(p);
        tap = copy ? _tap : null;
        Reset();
        if (copy) return true;
        _start = p;
        _when = now;
        _down = true;
        return false;
    }

    public void Move(Point p)
    {
        if (_down && !Near(p)) _down = false;
    }

    public void Release(Point p, Mark? mark = null)
    {
        if (!_down) return;
        _down = false;
        _armed = Near(p);
        // A pen tap produces a dot. Only this specific first tap may be
        // removed on a double click, never a previously drawn annotation.
        _tap = _armed ? mark : null;
    }
}
