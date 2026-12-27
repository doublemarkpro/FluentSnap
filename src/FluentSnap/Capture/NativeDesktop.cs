using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FluentSnap.Capture;

internal static class NativeDesktop
{
    public static Bitmap Freeze(Rectangle desktop)
    {
        // BitBlt does not guarantee valid alpha bytes. Treat the frame as opaque.
        var image = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb);
        try
        {
            CopyDesktop(image, desktop);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    internal static void CopyDesktop(Bitmap image, Rectangle desktop)
    {
        using var graphics = Graphics.FromImage(image);
        const uint srcCopy = 0x00CC0020, captureBlt = 0x40000000;
        var destination = graphics.GetHdc();
        nint source = 0;
        try
        {
            source = GetDC(0);
            if (source == 0)
                throw new InvalidOperationException("无法访问当前桌面。");
            if (!BitBlt(destination, 0, 0, desktop.Width, desktop.Height,
                    source, desktop.Left, desktop.Top, srcCopy | captureBlt))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            if (source != 0)
                ReleaseDC(0, source);
            graphics.ReleaseHdc(destination);
        }
    }

    // Snapshot the z-order before showing the overlay. Coordinates are physical
    // pixels relative to the frozen frame, even on monitors left of the primary.
    public static List<Rectangle> ListWindows(Rectangle desktop, List<nint>? handles = null,
        HashSet<Rectangle>? squareWindows = null)
    {
        const int extendedFrameBounds = 9, cloaked = 14;
        const int exStyle = -20, wsExTransparent = 0x20;
        var windows = new List<Rectangle>();
        var shell = GetShellWindow();
        if (!EnumWindows((window, _) =>
        {
            if (window == shell || !IsWindowVisible(window) || IsIconic(window)
                || (GetWindowLongW(window, exStyle) & wsExTransparent) != 0)
                return true;
            if (DwmGetWindowAttribute(window, cloaked, out int hidden, sizeof(int)) == 0 && hidden != 0)
                return true;
            if (DwmGetWindowAttribute(window, extendedFrameBounds, out Rect frame, Marshal.SizeOf<Rect>()) != 0
                && !GetWindowRect(window, out frame))
                return true;

            var original = Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
            var bounds = Rectangle.Intersect(original, desktop);
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                bool square = bounds != original || IsZoomed(window);
                bounds.Offset(-desktop.X, -desktop.Y);
                windows.Add(bounds);
                handles?.Add(window);
                if (square) squareWindows?.Add(bounds);
            }
            return true;
        }, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return windows;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    private delegate bool EnumCallback(nint window, nint param);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(nint destination, int x, int y, int width, int height,
        nint source, int sourceX, int sourceY, uint operation);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EnumWindows(EnumCallback callback, nint param);
    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();
    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")]
    private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(nint window, int index);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Rect bounds);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out Rect rect, int size);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
}
