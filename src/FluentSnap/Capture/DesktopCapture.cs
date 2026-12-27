using System.Drawing;
using System.Windows.Forms;
using FluentSnap.Editing;

namespace FluentSnap.Capture;

internal enum CaptureMode { Region, Window, FullScreen }
internal enum CaptureAction { Edit, Copy, Pin, Save, Ocr, Scroll }
internal sealed record CaptureResult(Bitmap Image, Rectangle ScreenBounds, CaptureAction Action, Mark[]? Marks = null,
    int CornerRadius = 0);

internal static class DesktopCapture
{
    // The caller owns the returned bitmap. A cancelled selection has no bitmap.
    public static Task<CaptureResult?> CaptureAsync(CaptureMode mode)
    {
        var result = new TaskCompletionSource<CaptureResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Keep the overlay's message loop off WinUI's dispatcher thread.
        var thread = new Thread(() =>
        {
            try
            {
                result.SetResult(Capture(mode));
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        })
        {
            Name = "FluentSnap capture",
            IsBackground = true
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static CaptureResult? Capture(CaptureMode mode)
    {
        var desktop = SystemInformation.VirtualScreen;
        var frame = NativeDesktop.Freeze(desktop);
        if (mode == CaptureMode.FullScreen)
            return new CaptureResult(frame, desktop, CaptureAction.Edit);

        CaptureResult? selection;
        nint scrollTarget = 0;
        using (frame)
        {
            // Enumerate the frozen desktop once, never on pointer movement. Freehand
            // selection must remain available if window enumeration is unavailable.
            List<Rectangle> windows;
            var handles = new List<nint>();
            var squareWindows = new HashSet<Rectangle>();
            try { windows = NativeDesktop.ListWindows(desktop, handles, squareWindows); }
            catch (System.ComponentModel.Win32Exception) when (mode == CaptureMode.Region) { windows = []; }
            using var overlay = new SelectionOverlay(frame, desktop, windows, mode == CaptureMode.Window, squareWindows);
            Run(overlay);
            selection = overlay.Result;
            if (selection is { Action: CaptureAction.Scroll })
            {
                var crop = selection.ScreenBounds;
                var center = new Point(crop.X - desktop.X + crop.Width / 2, crop.Y - desktop.Y + crop.Height / 2);
                int index = windows.FindIndex(r => r.Contains(center));
                if (index >= 0) scrollTarget = handles[index];
            }
        }

        // The full desktop and frozen overlay must both be gone before sampling live frames.
        if (selection?.Action != CaptureAction.Scroll) return selection;
        using (selection.Image)
        using (var scroll = new ScrollWindow(selection, scrollTarget))
        {
            Run(scroll);
            return scroll.Result;
        }
    }

    private static void Run(Form window)
    {
        Exception? failure = null;
        // Never leave a topmost capture window behind after a paint or input error.
        void OnError(object sender, ThreadExceptionEventArgs e)
        {
            failure = e.Exception;
            window.Close();
        }
        Application.ThreadException += OnError;
        try { Application.Run(window); }
        finally { Application.ThreadException -= OnError; }
        if (failure != null) throw new InvalidOperationException($"截图窗口出错，{failure.Message}", failure);
    }
}
