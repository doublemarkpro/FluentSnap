using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace FluentSnap;

// All live icons are swapped on the main dispatcher. The installation files
// remain unchanged so signed incremental updates still match the baseline.
internal sealed class ThemeIcons : IDisposable
{
    private const uint SetIcon = 0x80, GetIcon = 0x7F;
    private readonly nint _hwnd;
    private readonly AppWindow _window;
    private readonly Image _logo;
    private readonly TrayIcon _tray;
    private nint _small, _large;
    private uint _dpi;
    private uint? _rgb;
    private bool _disposed;

    internal ThemeIcons(nint hwnd, AppWindow window, Image logo, TrayIcon tray)
    {
        _hwnd = hwnd;
        _window = window;
        _logo = logo;
        _tray = tray;
        _dpi = GetDpiForWindow(hwnd);
        window.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "FluentSnap.ico"));
        _logo.Source ??= LogoSource(null);
        window.Changed += WindowChanged;
    }

    internal static byte[] CreateIco(uint rgb) => ThemeIconArtwork.CreateIco(rgb);

    internal static ImageSource LogoSource(uint? rgb)
    {
        using var stream = new MemoryStream(ThemeIconArtwork.Png(80, rgb), writable: false);
        using var source = stream.AsRandomAccessStream();
        var logo = new BitmapImage();
        logo.SetSource(source);
        return logo;
    }

    private void WindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange || args.DidSizeChange) Apply(_rgb);
    }

    internal void Apply(uint? rgb)
    {
        if (_disposed) return;
        uint dpi = GetDpiForWindow(_hwnd);
        if (dpi == 0 || (dpi == _dpi && rgb == _rgb)) return;
        nint small = 0, large = 0;
        try
        {
            small = Create(GetSystemMetricsForDpi(49, dpi), rgb); // SM_CXSMICON
            large = Create(GetSystemMetricsForDpi(11, dpi), rgb); // SM_CXICON
            if (small == 0 || large == 0) return;
            _logo.Source = LogoSource(rgb);
            // Only free our own handles. WM_SETICON may return framework-owned icons.
            SendMessageW(_hwnd, SetIcon, 0, small);
            SendMessageW(_hwnd, SetIcon, 1, large);
            (_small, small) = (small, _small);
            (_large, large) = (large, _large);
            _dpi = dpi;
            _rgb = rgb;
            _tray.SetIcon(rgb.HasValue ? _small : 0);
        }
        finally
        {
            if (small != 0) DestroyIcon(small);
            if (large != 0) DestroyIcon(large);
        }
    }

    private static nint Create(int edge, uint? rgb)
    {
        byte[] png = ThemeIconArtwork.Png(edge, rgb);
        return CreateIconFromResourceEx(png, (uint)png.Length, true, 0x00030000, edge, edge, 0);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _window.Changed -= WindowChanged;
        _tray.SetIcon(0);
        Release(0, _small);
        Release(1, _large);

        void Release(nuint kind, nint icon)
        {
            if (icon == 0) return;
            if (SendMessageW(_hwnd, GetIcon, kind, 0) == icon) SendMessageW(_hwnd, SetIcon, kind, 0);
            DestroyIcon(icon);
        }
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern nint CreateIconFromResourceEx(
        byte[] data, uint size, bool icon, uint version, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wp, nint lp);
}
