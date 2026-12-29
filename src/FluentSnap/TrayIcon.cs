using System.Runtime.InteropServices;
using System.Drawing;
using Microsoft.UI.Dispatching;

namespace FluentSnap;

internal enum TrayCommand { Show = 1, Capture, PinClipboard, TogglePins, Shortcuts, CheckUpdates, Quit, Unavailable }

// The WinUI HWND receives both tray callbacks and Explorer's TaskbarCreated broadcast.
internal sealed class TrayIcon : IDisposable
{
    private const uint Callback = 0x8000 + 37;
    private const int SubclassId = 2;
    private readonly nint _hwnd;
    private readonly Icon _icon;
    private readonly SubclassProc _proc;
    private readonly Action<TrayCommand> _command;
    private readonly bool _attached;
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private NotifyIconData _data;
    private static readonly int[] RetrySeconds = [1, 2, 4, 8, 15];
    private DispatcherQueueTimer? _retry;
    private int _retryIndex;
    private bool _disposed;
    internal bool Ready { get; private set; }
    internal bool Retrying => _retry != null;

    public TrayIcon(nint hwnd, string path, Action<TrayCommand> command)
    {
        _hwnd = hwnd;
        _command = command;
        _icon = new Icon(path, new Size(32, 32));
        _proc = WindowMessage;
        _data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = hwnd, Id = 1,
            Flags = 1 | 2 | 4, CallbackMessage = Callback, Icon = _icon.Handle, Text = "FluentSnap"
        };
        _attached = SetWindowSubclass(hwnd, _proc, SubclassId, 0);
        EnsureReady();
    }

    // Explorer can restart while the window is hidden. Confirm that the icon
    // still exists before hiding, and recreate it if the shell lost it.
    internal bool EnsureReady()
    {
        if (_disposed) return false;
        const uint add = 0, modify = 1;
        Ready = _attached && (Shell_NotifyIcon(modify, ref _data) || Shell_NotifyIcon(add, ref _data));
        if (Ready) StopRetry();
        else if (_retry == null)
        {
            // Explorer may still be starting, including immediately after TaskbarCreated.
            _retryIndex = 0;
            _retry = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _retry.IsRepeating = false;
            _retry.Tick += Retry;
            ScheduleRetry();
        }
        return Ready;
    }

    private void ScheduleRetry()
    {
        _retry!.Interval = TimeSpan.FromSeconds(RetrySeconds[_retryIndex]);
        _retry.Start();
    }

    private void Retry(DispatcherQueueTimer timer, object args)
    {
        if (_retry != timer || EnsureReady()) return;
        if (++_retryIndex < RetrySeconds.Length) ScheduleRetry();
        else
        {
            StopRetry();
            _command(TrayCommand.Unavailable);
        }
    }

    private void StopRetry()
    {
        if (_retry == null) return;
        _retry.Stop();
        _retry.Tick -= Retry;
        _retry = null;
    }

    public void SetHint(string shortcut)
    {
        var text = string.IsNullOrEmpty(shortcut) ? "FluentSnap" : $"FluentSnap  ·  区域截图 {shortcut}";
        if (text == _data.Text) return;
        _data.Text = text;
        EnsureReady();
    }

    // ThemeIcons owns the HICON. Retain it for Explorer restarts and retries,
    // then switch back to our original icon before the owner releases it.
    internal void SetIcon(nint handle)
    {
        if (_disposed) return;
        if (handle == 0) handle = _icon.Handle;
        if (_data.Icon == handle) return;
        _data.Icon = handle;
        EnsureReady();
    }

    private nint WindowMessage(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint data)
    {
        if (msg == _taskbarCreated && msg != 0) EnsureReady();
        if (msg != Callback) return DefSubclassProc(hwnd, msg, wp, lp);
        if (lp == 0x202) _command(TrayCommand.Show); // WM_LBUTTONUP
        if (lp == 0x205) Popup(); // WM_RBUTTONUP
        return 0;
    }

    private void Popup()
    {
        nint menu = CreatePopupMenu();
        if (menu == 0) return;
        try
        {
            AppendMenu(menu, 0, (uint)TrayCommand.Show, "打开 FluentSnap");
            AppendMenu(menu, 0, (uint)TrayCommand.Capture, "区域截图");
            AppendMenu(menu, 0, (uint)TrayCommand.PinClipboard, "剪贴板贴图");
            AppendMenu(menu, 0, (uint)TrayCommand.TogglePins, "隐藏 / 显示贴图");
            AppendMenu(menu, 0, (uint)TrayCommand.Shortcuts, "快捷键设置");
            AppendMenu(menu, 0, (uint)TrayCommand.CheckUpdates, "检查更新…");
            AppendMenu(menu, 0x800, 0, null);
            AppendMenu(menu, 0, (uint)TrayCommand.Quit, "退出 FluentSnap");
            GetCursorPos(out var point);
            SetForegroundWindow(_hwnd);
            int command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, _hwnd, 0);
            PostMessage(_hwnd, 0, 0, 0);
            if (command != 0) _command((TrayCommand)command);
        }
        finally { DestroyMenu(menu); }
    }

    public void Dispose()
    {
        _disposed = true;
        StopRetry();
        if (Ready) Shell_NotifyIcon(2, ref _data);
        if (_attached) RemoveWindowSubclass(_hwnd, _proc, SubclassId);
        _icon.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wp, nint lp);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint command, ref NotifyIconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? label);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserve, nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, uint message, nuint wp, nint lp);
}
