using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace FluentSnap;

internal sealed class WindowHost : IDisposable
{
    private readonly nint _hwnd;
    private readonly SubclassProc _procedure;
    private readonly Action<HotkeyAction> _onHotkey;
    private readonly HotkeyBindings _bindings;
    private readonly bool _attached;
    private HotkeyDialog? _dialog;

    public string? Warning => _attached ? _bindings.Warning : "无法接收全局快捷键，请重启应用。";
    public string GetShortcut(HotkeyAction action) => _bindings.GetShortcut(action);
    internal bool HasUnavailable => _attached && _bindings.HasUnavailable;

    internal void RetryUnavailable()
    {
        if (_dialog == null && HasUnavailable) _bindings.RegisterMissing();
    }

    public WindowHost(nint hwnd, AppWindow window, Action<HotkeyAction> onHotkey)
    {
        _hwnd = hwnd;
        _onHotkey = onHotkey;
        _procedure = HandleMessage;

        var area = DisplayArea.GetFromWindowId(window.Id, DisplayAreaFallback.Primary).WorkArea;
        int w = Math.Min(area.Width, Pixels(860)), h = Math.Min(area.Height, Pixels(602));
        window.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));

        _attached = SetWindowSubclass(_hwnd, _procedure, 1, 0);
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FluentSnap", "shortcuts.json");
        const uint noRepeat = 0x4000;
        _bindings = new HotkeyBindings(path,
            (id, chord) => _attached && RegisterHotKey(_hwnd, id, (uint)chord.Modifiers | noRepeat, (uint)chord.Key),
            id => UnregisterHotKey(_hwnd, id));
    }

    public async Task ShowSettingsAsync(XamlRoot root)
    {
        if (_dialog != null) return;
        _dialog = new HotkeyDialog(_bindings) { XamlRoot = root, RequestedTheme = AppTheme.Mode };
        try { await _dialog.ShowAsync(); }
        finally { _dialog = null; }
    }

    private int Pixels(int dip) => (int)Math.Round(dip * GetDpiForWindow(_hwnd) / 96.0);

    private nint HandleMessage(nint hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        const uint wmHotkey = 0x0312, wmGetMinMaxInfo = 0x0024;
        if (message == wmHotkey && _bindings.Resolve(wParam) is { } action)
        {
            if (_dialog is { } dialog)
            {
                // An already registered shortcut arrives as WM_HOTKEY instead of a KeyDown.
                if (_bindings.Requested[action] is { } chord)
                    dialog.DispatcherQueue.TryEnqueue(() => dialog.Record(chord));
            }
            else _onHotkey(action);
            return 0;
        }
        var result = DefSubclassProc(hwnd, message, wParam, lParam);
        if (message == wmGetMinMaxInfo)
        {
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            info.MinTrackSize = new PointInt32(Pixels(770), Pixels(500));
            Marshal.StructureToPtr(info, lParam, false);
        }
        return result;
    }

    public void Dispose()
    {
        _bindings.Dispose();
        if (_attached) RemoveWindowSubclass(_hwnd, _procedure, 1);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public PointInt32 Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
}
