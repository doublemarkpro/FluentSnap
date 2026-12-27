using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FluentSnap.Editing;

namespace FluentSnap.Capture;

// A hollow frame leaves the actual page interactive. Only the chosen rectangle
// is sampled and only for the lifetime of this controller.
internal sealed class ScrollWindow : Form
{
    private readonly Rectangle _area;
    private readonly Mark[]? _marks;
    private readonly ScrollStitcher _stitch;
    private readonly Bitmap _live;
    private readonly Outline _outline;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 165 };
    private readonly Button _auto, _undo;
    private readonly Rectangle _previewBox, _infoBox, _messageBox;
    private readonly bool _vertical;
    private readonly float _scale;
    private readonly Point _center;
    private readonly Font _regular, _heading;
    private Bitmap? _preview;
    private readonly nint _targetRoot;
    private bool _obscured;
    private string _message = "在框内向下滚动，或点自动滚动";
    private bool _automatic, _limit, _waitingForWheel;
    private long _next, _afterMove;
    private int _unchanged;
    private static readonly Color Ink = Color.FromArgb(28, 40, 59);
    private static readonly Color Accent = Color.FromArgb(0, 103, 192);
    public CaptureResult? Result { get; private set; }

    internal ScrollWindow(CaptureResult initial, nint targetRoot)
    {
        _targetRoot = targetRoot;
        _area = initial.ScreenBounds;
        _marks = initial.Marks;
        _center = new Point(_area.Left + _area.Width / 2, _area.Top + _area.Height / 2);
        _stitch = new ScrollStitcher(initial.Image);
        // The stitcher has copied the first viewport. Reuse the caller-owned
        // selection as our scratch surface until the scroll window closes.
        _live = initial.Image;
        Text = "FluentSnap 长截图";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = true;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.White;
        var monitor = Screen.FromRectangle(_area).Bounds;
        var handle = MonitorFromPoint(_center, 2);
        float scale = GetScaleFactorForMonitor(handle, out int percent) == 0 && percent > 0
            ? percent / 100f : DeviceDpi / 96f;
        var layout = Place(_area, monitor, scale);
        Bounds = layout.Bounds;
        _vertical = layout.Vertical;
        _scale = layout.Scale;
        _regular = new Font("Microsoft YaHei UI", 12.5f * _scale, GraphicsUnit.Pixel);
        _heading = new Font("Microsoft YaHei UI", 14 * _scale, FontStyle.Bold, GraphicsUnit.Pixel);
        _outline = new Outline(_area, Math.Max(2, U(2)));

        int h = ClientSize.Height, w = ClientSize.Width;
        int pad = U(12), gap = U(8), buttonH = U(32);
        _infoBox = new Rectangle(pad, U(40), w - 2 * pad, U(20));
        if (_vertical)
        {
            _previewBox = Rectangle.FromLTRB(pad, U(68), w - pad, h - U(142));
            _messageBox = new Rectangle(pad, _previewBox.Bottom + U(3), w - 2 * pad, U(49));
        }
        else
        {
            _infoBox = Rectangle.FromLTRB(U(118), U(9), w - pad, U(33));
            _messageBox = new Rectangle(pad, U(34), w - 2 * pad, U(22));
        }

        int y = h - pad - buttonH, row1 = _vertical ? y - buttonH - gap : y;
        int half = (w - 2 * pad - gap) / 2;
        int left = _vertical ? pad : U(206);
        _auto = AddButton("自动滚动", new(pad, row1, _vertical ? U(110) : U(107), buttonH), ToggleAutomatic);
        _undo = AddButton("撤回", new(_auto.Right + gap, row1,
            _vertical ? w - _auto.Right - gap - pad : left - _auto.Right - gap * 2, buttonH), Undo);
        var cancel = AddButton("取消", new(left, y, _vertical ? half : U(70), buttonH), Close);
        var done = AddButton("完成", new(cancel.Right + gap, y, w - pad - cancel.Right - gap, buttonH), Finish, true);
        CancelButton = cancel;
        AcceptButton = done;
        UpdatePreview();
        _timer.Tick += (_, _) => Tick();
    }

    private int U(int n) => (int)Math.Round(n * _scale);

    internal static (Rectangle Bounds, bool Vertical, float Scale) Place(Rectangle area, Rectangle monitor, float dpi)
    {
        float unit = Math.Min(dpi, Math.Min(monitor.Width / 384f, monitor.Height / 120f));
        int P(int n) => (int)Math.Round(n * unit);
        int gap = P(12);
        int ClampX(int x, int width) => Math.Clamp(x, monitor.Left + gap, Math.Max(monitor.Left + gap, monitor.Right - width - gap));
        int ClampY(int y, int height) => Math.Clamp(y, monitor.Top + gap, Math.Max(monitor.Top + gap, monitor.Bottom - height - gap));
        int w = P(206), h = Math.Min(P(444), monitor.Height - 2 * gap);
        if (h >= P(310))
        {
            if (monitor.Right - area.Right >= w + 2 * gap)
                return (new(area.Right + gap, ClampY(area.Top, h), w, h), true, unit);
            if (area.Left - monitor.Left >= w + 2 * gap)
                return (new(area.Left - gap - w, ClampY(area.Top, h), w, h), true, unit);
        }
        w = P(360);
        h = P(104);
        int x = ClampX(area.Right - w, w);
        int top = area.Bottom + gap + h <= monitor.Bottom ? area.Bottom + gap : area.Top - gap - h;
        return (new(x, ClampY(top, h), w, h), false, unit);
    }

    private Button AddButton(string label, Rectangle bounds, Action action, bool primary = false)
    {
        var button = new CommandButton(primary)
        {
            Text = label, AccessibleName = label, Font = _regular, Bounds = bounds, Cursor = Cursors.Hand
        };
        button.Click += (_, _) => action();
        Controls.Add(button);
        return button;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // A full-screen selection sometimes leaves no room around the crop.
        // In that case ask the compositor to omit our controls from live frames.
        if (Bounds.IntersectsWith(_area) && !SetWindowDisplayAffinity(Handle, 0x11))
        {
            _limit = true;
            _auto.Enabled = false;
            Message("工具栏无法避开选区，请留出边距重新框选");
            return;
        }
        if (_targetRoot == 0)
        {
            _limit = true;
            _auto.Enabled = false;
            Message("未找到窗口，请重新框选正文");
            return;
        }
        _outline.Show(this);
        _next = Environment.TickCount64 + 220;
        _timer.Start();
    }

    private bool SamePage(out nint child)
    {
        child = WindowFromPoint(_center);
        return _targetRoot != 0 && child != 0 && GetAncestor(child, 2) == _targetRoot;
    }

    private void ToggleAutomatic()
    {
        if (_automatic)
        {
            StopAutomatic("已暂停，可手动滚动或完成");
            return;
        }
        if (_limit) return;
        if (!SamePage(out _)) { Message("请先把原窗口移回选区"); return; }
        _automatic = true;
        _auto.Text = _auto.AccessibleName = "暂停";
        _unchanged = 0;
        _next = 0;
        Message("自动向下滚动中");
    }

    private void StopAutomatic(string status)
    {
        _automatic = _waitingForWheel = false;
        _auto.Text = _auto.AccessibleName = "自动滚动";
        Message(status);
    }

    private void Message(string text)
    {
        if (_message == text) return;
        _message = text;
        Invalidate(_messageBox);
    }

    private void Tick()
    {
        if (!ContainsFocus && GetAsyncKeyState((int)Keys.Escape) < 0) { Close(); return; }
        long now = Environment.TickCount64;
        if (now < _next || _limit) return;
        if (!SamePage(out var child))
        {
            if (!_obscured) StopAutomatic("选区被遮挡，请返回原窗口");
            _obscured = true;
            return;
        }
        if (_obscured)
        {
            _obscured = false;
            Message("已回到原窗口，可继续滚动");
        }
        if (_automatic && !_waitingForWheel)
        {
            // Send a single notch to the original scroll target. Never move the
            // mouse or inject a global wheel event into the foreground app.
            const uint wmMouseWheel = 0x020A;
            nint point = (_center.X & 0xffff) | (_center.Y << 16);
            if (!PostMessageW(child, wmMouseWheel, unchecked((nuint)(uint)(-120 << 16)), point))
            {
                StopAutomatic("无法自动滚动，请在框内手动滚动");
                return;
            }
            _waitingForWheel = true;
            _next = now + 395;
            return;
        }
        if (!_automatic)
        {
            if (_area.Contains(MousePosition)) _afterMove = now + 480;
            if (now > _afterMove) return;
        }
        Observe();
    }

    private void Observe()
    {
        NativeDesktop.CopyDesktop(_live, _area);
        var step = _stitch.Add(_live);
        switch (step)
        {
            case ScrollStep.Added:
                _unchanged = 0;
                _waitingForWheel = false;
                UpdatePreview();
                Message(_automatic ? "自动向下滚动中" : "拼接成功，继续滚动或完成");
                break;
            case ScrollStep.Unchanged:
                if (_automatic && ++_unchanged >= 3)
                    StopAutomatic(_stitch.Count > 1 ? "页面已停止滚动，可点击完成" : "页面未移动，请在框内手动滚动");
                break;
            case ScrollStep.NoMatch:
                StopAutomatic("未拼接，请向上回滚一点");
                break;
            case ScrollStep.Limit:
                _limit = true;
                _auto.Enabled = false;
                StopAutomatic("已达到长度上限，请点击完成");
                break;
        }
    }

    private void Undo()
    {
        if (!_stitch.Undo()) return;
        StopAutomatic("已撤回，请滚回上一段后继续");
        _limit = false;
        _auto.Enabled = true;
        _afterMove = 0;
        UpdatePreview();
    }

    private void Finish()
    {
        if (Result != null) return;
        _timer.Stop();
        if (!_limit && !_stitch.WaitingAfterUndo && SamePage(out _)) Observe();
        Result = new CaptureResult(_stitch.Render(), _area, CaptureAction.Edit, _marks);
        Close();
    }

    private void UpdatePreview()
    {
        _undo.Enabled = _stitch.CanUndo;
        _preview?.Dispose();
        _preview = _vertical ? _stitch.Preview(new Size(_previewBox.Width - U(8), _previewBox.Height - U(8))) : null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var edge = new Pen(Color.FromArgb(205, 215, 226));
        g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        ToolIcons.Draw(g, "Scroll", new RectangleF(U(12), U(12), U(18), U(18)), Accent);
        const TextFormatFlags single = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, "滚动长截图", _heading, new Rectangle(U(36), U(7), U(88), U(28)), Ink, single);
        TextRenderer.DrawText(g, $"{_area.Width} × {_stitch.Height} px    ·    {_stitch.Count} 段", _regular,
            _infoBox, Accent, single | (_vertical ? TextFormatFlags.Left : TextFormatFlags.Right));
        if (_preview != null)
        {
            using var paper = new SolidBrush(Color.FromArgb(239, 243, 249));
            g.FillRoundedRectangle(paper, _previewBox, new Size(U(6), U(6)));
            int x = _previewBox.Left + (_previewBox.Width - _preview.Width) / 2;
            int y = _previewBox.Top + (_previewBox.Height - _preview.Height) / 2;
            g.DrawImageUnscaled(_preview, x, y);
            g.DrawRectangle(edge, x - 1, y - 1, _preview.Width + 1, _preview.Height + 1);
        }
        TextRenderer.DrawText(g, _message, _regular, _messageBox, Color.FromArgb(55, 76, 105),
            TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Enter) { Finish(); return true; }
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == (Keys.Control | Keys.Z)) { Undo(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x007E && IsHandleCreated) BeginInvoke(Close);
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _outline.Dispose();
            _preview?.Dispose();
            _stitch.Dispose();
            _regular.Dispose();
            _heading.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class CommandButton(bool primary) : Button
    {
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            bool over = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
            var fill = primary ? over ? Color.FromArgb(0, 84, 157) : Accent :
                       over ? Color.FromArgb(220, 236, 254) : Color.FromArgb(239, 243, 248);
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(fill);
            g.FillRoundedRectangle(brush, ClientRectangle, new Size(6, 6));
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, !Enabled ? Color.Gray : primary ? Color.White : Ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
        }
    }

    private sealed class Outline : Form
    {
        protected override bool ShowWithoutActivation => true;
        public Outline(Rectangle area, int border)
        {
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Accent;
            Bounds = Rectangle.Inflate(area, border, border);
            var ring = new Region(ClientRectangle);
            ring.Exclude(new Rectangle(border, border, area.Width, area.Height));
            Region = ring;
        }
    }

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetScaleFactorForMonitor(nint monitor, out int percent);
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
}
