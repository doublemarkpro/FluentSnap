using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FluentSnap.Editing;

namespace FluentSnap.Capture;

internal sealed class SelectionOverlay : Form
{
    private readonly Bitmap _frame;
    private readonly Rectangle _desktop;
    private readonly bool _windowMode;
    private readonly SelectionSession _session;
    private readonly SelectionPinGesture _pin;
    private readonly CopyGesture _copy = new();
    private bool _copyOnRelease;
    private bool _showLoupe = true;
    private Point _cursor;
    private Point? _adjustedCorner;
    private Rectangle _lastLoupe, _lastHint;
    private readonly System.Windows.Forms.Timer _nudgeTimer = new() { Interval = 1050 };
    private readonly Icon? _appIcon;
    private readonly System.Windows.Forms.Timer _hintTimer = new() { Interval = 440 };
    private Rectangle _monitor;
    private SelectionToolbar? _toolbar;
    private SelectionToolbar.Button? _hover;
    private SelectionToolbar.Button? _pressed;
    private TextBox? _input;
    private Point _textOrigin;
    private bool _showHint;
    private bool _closing;

    public CaptureResult? Result { get; private set; }
    private bool PinBusy => _closing || _input != null || _pressed != null || _copyOnRelease;
    private bool MiddleBusy => PinBusy || ModifierKeys != Keys.None || (MouseButtons & ~MouseButtons.Middle) != 0;

    public SelectionOverlay(Bitmap frame, Rectangle desktop, List<Rectangle> windows, bool windowOnly,
        IReadOnlySet<Rectangle>? squareWindows = null)
    {
        _frame = frame;
        _desktop = desktop;
        _windowMode = windowOnly;
        _session = new SelectionSession(frame, windows, windowOnly, squareWindows);
        _pin = new SelectionPinGesture(_session);
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = desktop;
        ShowInTaskbar = true;
        TopMost = true;
        DoubleBuffered = true;
        SetStyle(ControlStyles.Opaque | ControlStyles.StandardDoubleClick, true);
        Cursor = _windowMode ? Cursors.Hand : Cursors.Cross;
        Text = "FluentSnap 截图";
        _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Icon = _appIcon;
        _nudgeTimer.Tick += (_, _) => HideCorner();
        _hintTimer.Tick += (_, _) =>
        {
            _hintTimer.Stop();
            _showHint = true;
            InvalidateBar();
        };
        var mouse = MousePosition;
        mouse.Offset(-desktop.X, -desktop.Y);
        _cursor = mouse;
        SetMonitor(mouse);
        _session.Update(mouse);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = _desktop;
        Activate();
        // A hotkey may leave focus in the previous window until the first click.
        if (!ContainsFocus)
        {
            var timer = new System.Windows.Forms.Timer { Interval = 50 };
            timer.Tick += (_, _) =>
            {
                if (ContainsFocus) timer.Stop();
                else if (GetAsyncKeyState((int)Keys.Escape) < 0) Close();
            };
            Disposed += (_, _) => timer.Dispose();
            timer.Start();
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closing = true;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hintTimer.Dispose();
            _nudgeTimer.Dispose();
            _session.Dispose();
            _input?.Font.Dispose();
            _input = null;
            _appIcon?.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // Wait for focus transitions between the form and its inline editor.
        if (!_closing && IsHandleCreated)
            BeginInvoke(() => { if (!_closing && !ContainsFocus) Close(); });
    }

    protected override void WndProc(ref Message m)
    {
        const int wmDisplayChange = 0x007E, wmMouseWheel = 0x020A, wmMouseHWheel = 0x020E;
        if (m.Msg is wmMouseWheel or wmMouseHWheel) _pin.Reset();
        if (m.Msg == wmDisplayChange && !_closing && IsHandleCreated)
            BeginInvoke(Close);
        base.WndProc(ref m);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture) _pin.Reset();
        base.OnMouseCaptureChanged(e);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        _copy.Reset();
        _pin.Reset();
        if (_input != null && keyData is Keys.Escape or Keys.Enter)
        {
            EndText(keyData == Keys.Enter);
            return true;
        }
        if (keyData == Keys.Escape)
        {
            Close();
            return true;
        }
        if (_input == null && keyData == Keys.M)
        {
            _showLoupe = !_showLoupe;
            Invalidate();
            return true;
        }
        if (_input == null && keyData == Keys.Tab && !_windowMode && !_session.Ready && !_session.Dragging)
        {
            _session.ToggleSnap(_cursor);
            Invalidate();
            return true;
        }
        if (!_session.Ready || _session.Dragging || _input != null)
            return base.ProcessCmdKey(ref msg, keyData);
        // Bit 30 is set for auto-repeat, including Space held through a drag.
        if (_pin.Space(keyData, ((long)msg.LParam & (1L << 30)) != 0, MouseButtons, PinBusy))
        {
            Finish(CaptureAction.Pin);
            return true;
        }
        switch (keyData)
        {
            case Keys.R:
                if (((long)msg.LParam & (1L << 30)) == 0 && !PinBusy)
                {
                    _session.ToggleCorners();
                    RefreshBar();
                }
                break;
            case Keys.Enter:
            case Keys.Control | Keys.C: Finish(CaptureAction.Copy); break;
            case Keys.Control | Keys.S: Finish(CaptureAction.Save); break;
            case Keys.Control | Keys.P: Finish(CaptureAction.Pin); break;
            case Keys.Control | Keys.T: Finish(CaptureAction.Ocr); break;
            case Keys.Control | Keys.L:
                if (SelectionToolbar.CanScroll(_session.Area)) Finish(CaptureAction.Scroll);
                break;
            case Keys.Control | Keys.Z: _session.Undo(); Invalidate(); break;
            case Keys.Control | Keys.Y: _session.Redo(); Invalidate(); break;
            default:
                var key = keyData & Keys.KeyCode;
                if (key is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down))
                    return base.ProcessCmdKey(ref msg, keyData);
                bool leading = keyData.HasFlag(Keys.Control);
                int dx = key == Keys.Left ? -1 : key == Keys.Right ? 1 : 0;
                int dy = key == Keys.Up ? -1 : key == Keys.Down ? 1 : 0;
                bool resize = leading || keyData.HasFlag(Keys.Shift);
                _session.Nudge(dx, dy, resize, leading);
                var area = _session.Area;
                var corner = (resize ? leading : dx + dy < 0)
                    ? area.Location : new Point(area.Right - 1, area.Bottom - 1);
                SetMonitor(corner);
                _adjustedCorner = corner;
                _nudgeTimer.Stop();
                _nudgeTimer.Start();
                RefreshBar();
                break;
        }
        return true;
    }

    private void Finish(CaptureAction action)
    {
        if (_closing || !_session.Ready) return;
        EndText(true);
        Result = _session.Finish(action, _desktop.Location);
        Close();
    }

    private void Execute(SelectionToolbar.Button button)
    {
        switch (button.Key)
        {
            case "Cancel": Close(); return;
            case "Done": Finish(CaptureAction.Copy); return;
            case "Pin": Finish(CaptureAction.Pin); return;
            case "Ocr": Finish(CaptureAction.Ocr); return;
            case "Scroll": Finish(CaptureAction.Scroll); return;
            case "Save": Finish(CaptureAction.Save); return;
            case "Edit": Finish(CaptureAction.Edit); return;
        }
        SelectionToolbar.Apply(button, _session);
        RefreshBar();
    }

    private void BeginText(Point p)
    {
        float size = _session.Width * 6;
        int height = (int)Math.Ceiling(size * 1.8);
        var selection = _session.Area;
        int y = Math.Max(selection.Top, Math.Min(p.Y, selection.Bottom - height));
        int x = Math.Max(selection.Left, Math.Min(p.X, selection.Right - (int)(size * 1.5)));
        _textOrigin = new(x, y);
        _input = new TextBox
        {
            Location = _textOrigin,
            Width = Math.Max(40, Math.Min(selection.Right - x, (int)(350 * _session.Scale))),
            Font = new Font("Microsoft YaHei UI", size, GraphicsUnit.Pixel),
            ForeColor = _session.Ink,
            BackColor = _session.Ink.GetBrightness() > 0.5f ? Color.FromArgb(36, 40, 49) : Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            PlaceholderText = "输入文字，回车确认"
        };
        _copy.Release(p);
        _input.MouseDown += (sender, args) =>
        {
            if (_input == null || args.Button != MouseButtons.Left) return;
            var point = PointToClient(_input.PointToScreen(args.Location));
            if (_input.Text.Length == 0 && _copy.Press(point, out _))
                BeginInvoke(() => Finish(CaptureAction.Copy));
            _copy.Reset();
        };
        Controls.Add(_input);
        _input.Focus();
        Invalidate();
    }

    private void EndText(bool commit)
    {
        if (_input == null) return;
        if (commit) _session.AddText(_textOrigin, _input.Text);
        var input = _input;
        _input = null;
        var font = input.Font;
        input.Dispose();
        font.Dispose();
        Focus();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        _pin.Reset();
        if (e.Button == MouseButtons.Right)
        {
            Close();
            return;
        }
        if (e.Button == MouseButtons.Middle)
        {
            if (_pin.Press(e.Location, _toolbar, MiddleBusy, Environment.TickCount64))
            {
                _copy.Reset();
                Capture = true;
            }
            return;
        }
        if (e.Button != MouseButtons.Left || _closing || _copyOnRelease) return;
        _cursor = e.Location;
        HideCorner();
        bool editing = _input != null;
        if (_input is { TextLength: > 0 }) _copy.Reset();
        EndText(true);
        if (_toolbar?.Contains(e.Location) == true)
        {
            _copy.Reset();
            _pressed = _toolbar.Hit(e.Location);
            SetHover(null);
            return;
        }
        if (!_session.Ready) _session.Update(e.Location);
        if (_session.Area.Contains(e.Location))
        {
            if (_copy.Press(e.Location, out var tap) && _session.Ready)
            {
                _session.DiscardTap(tap);
                // Keep the overlay until mouse-up to avoid delivering the release
                // to a window beneath it.
                _copyOnRelease = true;
                Capture = true;
                return;
            }
        }
        else _copy.Reset();
        if (editing) return;
        SetMonitor(e.Location);
        if (_session.Begin(e.Location))
        {
            BeginText(e.Location);
            return;
        }
        if (!_session.Dragging) return;
        Capture = true;
        SetHover(null);
        Invalidate();
        _toolbar = null;
    }

    private void HideCorner()
    {
        if (_adjustedCorner == null) return;
        _adjustedCorner = null;
        _nudgeTimer.Stop();
        if (!_lastLoupe.IsEmpty) Invalidate(_lastLoupe);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_closing || _copyOnRelease) return;
        _pin.Move(e.Location, _toolbar);
        _copy.Move(e.Location);
        if (e.Location != _cursor) HideCorner();
        _cursor = e.Location;
        if (_session.Ready && !_session.Dragging)
        {
            SetHover(_toolbar?.Hit(e.Location));
            Cursor = _toolbar?.Contains(e.Location) == true
                ? _hover != null && SelectionToolbar.Enabled(_hover, _session) ? Cursors.Hand : Cursors.Default
                : CursorAt(e.Location);
            return;
        }

        var previous = _session.Area;
        if (!_session.Drawing) SetMonitor(e.Location);
        _session.Update(e.Location);
        if (_showLoupe && !_session.Drawing)
        {
            if (!_lastLoupe.IsEmpty) Invalidate(_lastLoupe);
            var bounds = PixelLoupe.Bounds(_cursor, _monitor, _session.Scale, _session.Area, _lastHint);
            if (!bounds.IsEmpty) Invalidate(bounds);
        }
        if (!_session.Drawing && previous == _session.Area) return;
        int margin = (int)Math.Ceiling(12 * _session.Scale);
        if (!previous.IsEmpty) Invalidate(Rectangle.Inflate(previous, margin, margin));
        if (!_session.Area.IsEmpty) Invalidate(Rectangle.Inflate(_session.Area, margin, margin));
        if (!_session.Drawing)
            Invalidate(new Rectangle(_monitor.Left, _monitor.Top, _monitor.Width, (int)(100 * _session.Scale)));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Middle)
        {
            if (_pin.Release(e.Location, _toolbar, MiddleBusy, Environment.TickCount64))
                Finish(CaptureAction.Pin);
            return;
        }
        if (e.Button != MouseButtons.Left || _closing) return;
        _cursor = e.Location;
        if (_copyOnRelease)
        {
            _copyOnRelease = false;
            Finish(CaptureAction.Copy);
            return;
        }
        if (_pressed != null)
        {
            var clicked = _pressed;
            _pressed = null;
            if (_toolbar?.Hit(e.Location) == clicked && SelectionToolbar.Enabled(clicked, _session))
                Execute(clicked);
            return;
        }
        if (!_session.Dragging) return;
        var added = _session.End(e.Location);
        _copy.Release(e.Location, added);
        Capture = false;
        RefreshBar();
        Cursor = CursorAt(e.Location);
    }

    private Cursor CursorAt(Point p)
    {
        var edge = _session.EdgeAt(p);
        return edge switch
        {
            Edge.Left or Edge.Right => Cursors.SizeWE,
            Edge.Top or Edge.Bottom => Cursors.SizeNS,
            Edge.Left | Edge.Top or Edge.Right | Edge.Bottom => Cursors.SizeNWSE,
            Edge.Left | Edge.Bottom or Edge.Right | Edge.Top => Cursors.SizeNESW,
            _ when !_session.Ready => _windowMode ? Cursors.Hand : Cursors.Cross,
            _ when !_session.Area.Contains(p) => Cursors.Default,
            _ when _session.Tool == MarkTool.Text => Cursors.IBeam,
            _ => _session.Tool == null ? Cursors.SizeAll : Cursors.Cross
        };
    }

    private void SetMonitor(Point point)
    {
        if (_monitor.Contains(point)) return;
        point.Offset(_desktop.Location);
        _monitor = Screen.FromPoint(point).Bounds;
        _monitor.Offset(-_desktop.X, -_desktop.Y);
        // This single HWND spans multiple screens. Its own DPI can be that
        // of another screen, so follow the monitor of the current selection.
        nint monitor = MonitorFromPoint(point, 2);
        _session.Scale = GetScaleFactorForMonitor(monitor, out int percent) == 0 && percent > 0
            ? percent / 100f : DeviceDpi / 96f;
        Invalidate();
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("shcore.dll")]
    private static extern int GetScaleFactorForMonitor(nint monitor, out int percent);

    private void RefreshBar()
    {
        SetHover(null);
        _toolbar = _session.Ready ? new SelectionToolbar(_session, _monitor) : null;
        Invalidate();
    }

    private void SetHover(SelectionToolbar.Button? next)
    {
        if (_hover == next) return;
        _hover = next;
        _hintTimer.Stop();
        _showHint = false;
        if (next != null) _hintTimer.Start();
        InvalidateBar();
    }

    private void InvalidateBar()
    {
        if (_toolbar == null) return;
        var bounds = _toolbar.Options.IsEmpty ? _toolbar.Main : RectangleF.Union(_toolbar.Main, _toolbar.Options);
        Invalidate(Rectangle.Ceiling(RectangleF.Inflate(bounds, _session.Scale * 95, _session.Scale * 45)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        float scale = _session.Scale;
        Selection.DrawFrame(graphics, _frame, _session.Area, scale, _session.CornerRadius);
        _session.DrawMarks(graphics);
        if (!_session.Ready || (_session.Dragging && !_session.Drawing))
        {
            var previousHint = _lastHint;
            _lastHint = DrawHint(graphics, scale);
            DrawLoupe(graphics, _cursor, _lastHint);
            if (previousHint != _lastHint && !_lastLoupe.IsEmpty) Invalidate(_lastLoupe);
            return;
        }
        _lastLoupe = Rectangle.Empty;
        if (_session.Dragging) return;

        var r = _session.Area;
        float d = 8 * scale;
        using var edge = new Pen(Color.FromArgb(0, 103, 192), scale * 1.5f);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (int x in new[] { r.Left, r.Left + r.Width / 2, r.Right })
        foreach (int y in new[] { r.Top, r.Top + r.Height / 2, r.Bottom })
        {
            if (x != r.Left && x != r.Right && y != r.Top && y != r.Bottom) continue;
            var grip = new RectangleF(x - d / 2, y - d / 2, d, d);
            graphics.FillEllipse(Brushes.White, grip);
            graphics.DrawEllipse(edge, grip);
        }
        _lastHint = DrawHint(graphics, scale);
        if (_adjustedCorner is { } corner) DrawLoupe(graphics, corner, _lastHint);
        _toolbar?.Draw(graphics, _session, _hover, _showHint);
    }

    private void DrawLoupe(Graphics g, Point point, Rectangle avoid)
    {
        _lastLoupe = Rectangle.Empty;
        if (!_showLoupe) return;
        if (_toolbar != null)
        {
            var bar = _toolbar.Options.IsEmpty ? _toolbar.Main : RectangleF.Union(_toolbar.Main, _toolbar.Options);
            var candidate = PixelLoupe.Bounds(point, _monitor, _session.Scale, _session.Area, avoid);
            if (bar.IntersectsWith(candidate)) avoid = Rectangle.Ceiling(bar);
        }
        _lastLoupe = PixelLoupe.Bounds(point, _monitor, _session.Scale, _session.Area, avoid);
        PixelLoupe.Draw(g, _frame, point, _desktop.Location, _monitor, _session.Scale, _session.Area, avoid);
    }

    private Rectangle DrawHint(Graphics g, float scale)
    {
        using var font = new Font("Microsoft YaHei UI", (_session.Ready ? 12 : 14) * scale, GraphicsUnit.Pixel);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        string hint;
        RectangleF box;
        if (_toolbar != null && _session.Ready && !_session.Dragging)
        {
            (hint, box) = _toolbar.SelectionHint(g, font, _session, _input != null);
            if (box.IsEmpty) return Rectangle.Empty;
        }
        else
        {
            var r = _session.Area;
            string dimensions = r.IsEmpty ? "" : $"{r.Width} × {r.Height} px";
            string action = _windowMode ? "单击选择窗口" : _session.Marquee ? "松开标注" :
                _session.SnapWindows ? "单击选窗口，拖动框选   ·   Tab 关闭吸附" :
                _session.CanSnap ? "拖动框选   ·   Tab 开启吸附" : "拖动框选";
            hint = _session.Ready ? dimensions :
                (r.IsEmpty ? action : $"{dimensions}   ·   {action}") + "   ·   M 放大镜   ·   Esc 取消";
            float padding = (_session.Ready ? 8 : 15) * scale, vertical = (_session.Ready ? 5 : 9) * scale;
            var size = g.MeasureString(hint, font);
            if (size.Width + 2 * padding > _monitor.Width)
            {
                hint = _session.Ready ? dimensions : _windowMode ? "单击选择窗口" : "拖动框选   ·   M 放大镜";
                size = g.MeasureString(hint, font);
            }
            float w = size.Width + 2 * padding, h = size.Height + 2 * vertical;
            if (w > _monitor.Width || h > _monitor.Height) return Rectangle.Empty;
            box = new RectangleF(_monitor.Left + (_monitor.Width - w) / 2, _monitor.Top + 28 * scale, w, h);
        }
        using var background = new SolidBrush(Color.FromArgb(235, 23, 32, 47));
        g.FillRoundedRectangle(background, box, new SizeF(7 * scale, 7 * scale));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(hint, font, Brushes.White, box, format);
        return Rectangle.Ceiling(box);
    }
}
