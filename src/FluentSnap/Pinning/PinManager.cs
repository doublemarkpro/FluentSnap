using System.Drawing;
using System.Windows.Forms;

namespace FluentSnap.Pinning;

// All pins share one lazy STA. No worker or control is left running when the last pin closes.
internal static class PinManager
{
    private static readonly object Gate = new();
    private static Session? _session;
    private static int _count;

    // Includes pending Show requests and hidden pins.
    public static int Count { get { lock (Gate) return _count; } }

    // Ownership of image transfers to the pin even when creation fails.
    public static void Show(Bitmap image, Rectangle? screenBounds = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        try
        {
            lock (Gate)
            {
                var session = _session ??= new Session();
                session.Post(() => session.Open(image, screenBounds));
                _count++;
            }
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    public static void ToggleVisibility()
    {
        lock (Gate) _session?.Post(_session.ToggleVisibility);
    }

    internal static void RefreshAppearance()
    {
        lock (Gate) _session?.Post(_session.RefreshAppearance);
    }

    public static void CloseAll()
    {
        lock (Gate) _session?.Post(_session.CloseAll);
    }

    public static Task CloseAllAsync()
    {
        lock (Gate)
        {
            if (_session == null) return Task.CompletedTask;
            var done = _session.Closed.Task;
            _session.Post(_session.CloseAll);
            return done;
        }
    }

    private sealed class Session
    {
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // Only accessed on the pin STA. Gate protects the dispatcher and startup queue.
        private readonly List<PinWindow> _windows = [];
        private readonly Queue<Action> _startup = new();
        private Control? _dispatcher;

        internal Session()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "FluentSnap pins" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        public void Post(Action command)
        {
            if (_dispatcher == null) _startup.Enqueue(command);
            else _dispatcher.BeginInvoke(command);
        }

        private void Run()
        {
            using var dispatcher = new Control();
            _ = dispatcher.Handle;
            lock (Gate)
            {
                _dispatcher = dispatcher;
                while (_startup.TryDequeue(out var command)) dispatcher.BeginInvoke(command);
            }
            try { Application.Run(); }
            finally { Closed.TrySetResult(); }
        }

        public void Open(Bitmap image, Rectangle? bounds)
        {
            PinWindow? window = null;
            try
            {
                window = new PinWindow(image, bounds);
                _windows.Add(window);
                window.Disposed += (_, _) => Release(window);
                window.Show();
            }
            catch (Exception ex)
            {
                if (window != null) window.Dispose();
                else
                {
                    image.Dispose();
                    Release(null);
                }
                MessageBox.Show($"无法显示贴图。{ex.Message}", "FluentSnap",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void Release(PinWindow? window)
        {
            if (window != null) _windows.Remove(window);
            lock (Gate)
            {
                if (--_count != 0) return;
                _session = null;
                // Let the current Close/Dispose finish before unwinding the message loop.
                _dispatcher!.BeginInvoke(Application.ExitThread);
            }
        }

        public void RefreshAppearance()
        {
            foreach (var window in _windows) window.Invalidate();
        }

        public void ToggleVisibility()
        {
            bool hide = _windows.Any(window => window.Visible);
            foreach (var window in _windows)
            {
                if (hide) window.Hide();
                else window.RestoreWithoutFocus();
            }
        }

        public void CloseAll()
        {
            foreach (var window in _windows.ToArray()) window.Close();
        }
    }
}
