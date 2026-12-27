using System.Runtime.InteropServices;
using System.Drawing;

namespace FluentSnap;

internal enum TrayCommand { Show = 1, Capture, PinClipboard, TogglePins, Shortcuts, CheckUpdates, Quit, Unavailable }

// Attach to the existing WinUI message pump. No polling, second window or background service.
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
    internal bool Ready { get; private set; }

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
        const uint add = 0, modify = 1;
        Ready = _attached && (Shell_NotifyIcon(modify, ref _data) || Shell_NotifyIcon(add, ref _data));
        return Ready;
    }

    public void SetHint(string shortcut)
    {
        _data.Text = string.IsNullOrEmpty(shortcut) ? "FluentSnap" : $"FluentSnap  ·  区域截图 {shortcut}";
        EnsureReady();
    }

    private nint WindowMessage(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint data)
    {
        if (msg == _taskbarCreated && msg != 0 && !EnsureReady())
            _command(TrayCommand.Unavailable);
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
