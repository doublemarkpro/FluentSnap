using System.Drawing;
using System.Windows.Forms;

namespace FluentSnap.Pinning;

internal sealed class PinWindow : Form
{
    private readonly Bitmap _image;
    private readonly ContextMenuStrip _menu = new();
    private ContextMenuStrip? _opacityChoices;
    private readonly System.Windows.Forms.Timer _noticeTimer = new() { Interval = 1400 };
    private string? _notice;
    private Point? _dragOffset;
    private PinAction _hovered;
    private PinAction _pressed;
    private bool _inside, _restore, _transferring, _closeAfterTransfer;
    private double _zoom;

    private float DpiScale => DeviceDpi / 96f;
    private int OpacityPercent => (int)Math.Round(Opacity * 100);
    private Rectangle Bar => _inside && _dragOffset == null
        ? PinChrome.Bar(ClientSize, DpiScale) : Rectangle.Empty;
    protected override bool ShowWithoutActivation => _restore;

    public PinWindow(Bitmap image, Rectangle? selection)
    {
        _image = image;
        Text = "FluentSnap 贴图";
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        MaximizeBox = MinimizeBox = false;
        Cursor = Cursors.SizeAll;
        // Avoid a full window-sized double buffer at 4K and high zoom levels.
        SetStyle(ControlStyles.Opaque | ControlStyles.ResizeRedraw | ControlStyles.StandardDoubleClick, true);
        SetInitialBounds(selection);
        BuildMenu();
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer.Stop();
            _notice = null;
            Invalidate();
        };
    }

    private void SetInitialBounds(Rectangle? selection)
    {
        var work = selection.HasValue ? Screen.FromRectangle(selection.Value).WorkingArea
                                     : Screen.FromPoint(MousePosition).WorkingArea;
        var initial = PinLayout.Initial(_image.Size, selection, work);
        _zoom = initial.Zoom;
        // Keep the outline outside the captured pixels, including at 1:1 zoom.
        Bounds = Rectangle.Inflate(initial.Bounds, 1, 1);
    }

    public void RestoreWithoutFocus()
    {
        _restore = true;
        try
        {
            EnsureOnScreen();
            Show();
        }
        finally { _restore = false; }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        _inside = false;
        _hovered = _pressed = PinAction.None;
        _dragOffset = null;
        Cursor = Cursors.SizeAll;
    }

    private void EnsureOnScreen()
    {
        if (!IsDisposed && !Screen.AllScreens.Any(screen => screen.Bounds.IntersectsWith(Bounds)))
            SetInitialBounds(null);
    }

    protected override void WndProc(ref Message m)
    {
        const int wmDisplayChange = 0x007E;
        if (m.Msg == wmDisplayChange && IsHandleCreated) BeginInvoke(EnsureOnScreen);
        base.WndProc(ref m);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        // The image is in physical pixels. Only the controls follow the monitor scale.
        e.Cancel = true;
        base.OnDpiChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) =>
        PinChrome.Draw(e.Graphics, _image, ClientSize, TopMost, Bar, _hovered, DpiScale, _notice, OpacityPercent);

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _inside = true;
        UpdateHover(PointToClient(MousePosition));
        InvalidateBar();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateBar();
        _inside = false;
        _hovered = PinAction.None;
        Cursor = Cursors.SizeAll;
    }

    private void InvalidateBar()
    {
        var bar = Bar;
        if (bar.IsEmpty) return;
        int pad = (int)Math.Ceiling(5 * DpiScale);
        var pin = PinChrome.StatusButtons(bar).Pin;
        if (!pin.IsEmpty)
        {
            bar = Rectangle.Union(pin, bar);
            int hint = (int)Math.Ceiling(48 * DpiScale);
            Invalidate(new Rectangle(0, ClientSize.Height - hint, ClientSize.Width, hint));
        }
        Invalidate(Rectangle.Inflate(bar, pad, pad));
    }

    private void UpdateHover(Point location)
    {
        var action = PinChrome.HitTest(Bar, location);
        if (action == _hovered) return;
        _hovered = action;
        Cursor = action == PinAction.None ? Cursors.SizeAll : Cursors.Hand;
        InvalidateBar();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _pressed = PinChrome.HitTest(Bar, e.Location);
        if (_pressed != PinAction.None) return;
        if (e.Clicks >= 2)
        {
            Close();
            return;
        }
        InvalidateBar();
        _dragOffset = e.Location;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragOffset is { } offset)
            Location = MousePosition - (Size)offset;
        else
            UpdateHover(e.Location);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _dragOffset != null)
        {
            _dragOffset = null;
            InvalidateBar();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right)
        {
            _menu.Show(this, e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        var action = _pressed;
        _pressed = PinAction.None;
        _dragOffset = null;
        Capture = false;
        UpdateHover(e.Location);
        InvalidateBar();
        if (action != _hovered) return;
        switch (action)
        {
            case PinAction.Copy: Transfer(save: false); break;
            case PinAction.More: _menu.Show(this, new Point(Bar.Left, Bar.Bottom + 4)); break;
            case PinAction.Close: Close(); break;
            case PinAction.TopMost: ToggleTopMost(); break;
            case PinAction.Opacity:
                if (_opacityChoices == null)
                {
                    _opacityChoices = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
                    AddOpacityChoices(_opacityChoices);
                }
                _opacityChoices.Show(this, new Point(PinChrome.StatusButtons(Bar).Opacity.Left, Bar.Bottom + 4));
                break;
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_dragOffset != null || e.Delta == 0) return;
        if ((ModifierKeys & Keys.Control) != 0 || PinChrome.HitTest(Bar, e.Location) == PinAction.Opacity)
            SetOpacity(Opacity * 100 + e.Delta / 12d);
        else
            ZoomTo(PinLayout.WheelZoom(_image.Size, _zoom, e.Delta), PointToScreen(e.Location));
    }

    private void ZoomTo(double zoom, Point anchor)
    {
        var current = Rectangle.Inflate(Bounds, -1, -1);
        _zoom = zoom;
        Bounds = Rectangle.Inflate(PinLayout.ZoomAt(current, _image.Size, zoom, anchor), 1, 1);
        UpdateHover(PointToClient(MousePosition));
        Notice($"缩放 {zoom:P0}");
    }

    private void ResetZoom()
    {
        var visible = Rectangle.Intersect(Bounds, Screen.FromRectangle(Bounds).Bounds);
        // A heavily enlarged pin's center can be far outside the desktop.
        ZoomTo(1, new Point(visible.Left + visible.Width / 2, visible.Top + visible.Height / 2));
        EnsureOnScreen();
    }

    private void SetOpacity(double percent)
    {
        Opacity = Math.Clamp(percent, 20, 100) / 100d;
        Notice($"不透明度 {Opacity:P0}");
    }

    private void ToggleTopMost()
    {
        TopMost = !TopMost;
        Notice(TopMost ? "已置顶" : "已取消置顶");
    }

    private void Notice(string message)
    {
        _notice = message;
        _noticeTimer.Stop();
        _noticeTimer.Start();
        Invalidate();
    }

    private void BuildMenu()
    {
        ToolStripMenuItem Add(string text, string shortcut, Action action)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => action()) { ShortcutKeyDisplayString = shortcut };
            _menu.Items.Add(item);
            return item;
        }

        _menu.ShowImageMargin = false;
        _menu.ShowCheckMargin = true;
        Add("复制图片", "Ctrl+C", () => Transfer(save: false));
        Add("另存为 PNG…", "Ctrl+S", () => Transfer(save: true));
        _menu.Items.Add(new ToolStripSeparator());
        var topmost = Add("窗口置顶", "T", ToggleTopMost);
        Add("还原为原始大小", "Ctrl+0", ResetZoom);
        var opacity = new ToolStripMenuItem("不透明度");
        AddOpacityChoices(opacity.DropDown);
        _menu.Items.Add(opacity);
        _menu.Items.Add(new ToolStripSeparator());
        Add("关闭贴图", "Esc", Close);
        _menu.Opening += (_, _) =>
        {
            topmost.Checked = TopMost;
            opacity.Text = $"不透明度  {Opacity:P0}";
        };
    }

    private void AddOpacityChoices(ToolStripDropDown list)
    {
        for (int i = 100; i >= 20; i -= 10)
        {
            int percent = i;
            list.Items.Add(new ToolStripMenuItem($"{percent}%", null, (_, _) => SetOpacity(percent)) { Tag = percent });
        }
        list.Opening += (_, _) =>
        {
            foreach (ToolStripMenuItem item in list.Items)
                item.Checked = (int)item.Tag! == OpacityPercent;
        };
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape: Close(); break;
            case Keys.T: ToggleTopMost(); break;
            case Keys.Control | Keys.C: Transfer(save: false); break;
            case Keys.Control | Keys.S: Transfer(save: true); break;
            case Keys.Control | Keys.D0:
            case Keys.Control | Keys.NumPad0: ResetZoom(); break;
            default: return base.ProcessCmdKey(ref msg, keyData);
        }
        return true;
    }

    private async void Transfer(bool save)
    {
        if (_transferring) return;
        _transferring = true;
        try
        {
            Activate();
            var file = save ? await ImageTransfer.PickSaveFileAsync(Handle) : null;
            if (save && file == null) return;
            // Encoding is asynchronous and cannot lock the image used by OnPaint.
            using var snapshot = (Bitmap)_image.Clone();
            if (file != null) await ImageTransfer.SaveAsync(file, snapshot);
            else await ImageTransfer.CopyAsync(snapshot);
            Notice(save ? "图片已保存" : "已复制图片");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"操作失败。{ex.Message}", "FluentSnap", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _transferring = false;
            if (_closeAfterTransfer) Close();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_transferring && e.CloseReason == CloseReason.UserClosing)
            e.Cancel = _closeAfterTransfer = true;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _noticeTimer.Dispose();
            _menu.Dispose();
            _opacityChoices?.Dispose();
            _image.Dispose();
        }
        base.Dispose(disposing);
    }
}
