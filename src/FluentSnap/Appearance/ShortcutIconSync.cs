namespace FluentSnap;

// Only committed colors reach this class. Shell COM work runs on a short-lived
// STA, never on the capture thread. No timers poll for new shortcut files.
internal sealed class ShortcutIconSync : IDisposable
{
    private readonly ShortcutIconStore? _store;
    private readonly object _gate = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _delay;
    private bool _closed, _running, _pending;
    private uint? _rgb;

    internal event Action? Failed;

    internal ShortcutIconSync() : this(ShortcutIconStore.ForCurrentProcess()) { }

    internal ShortcutIconSync(ShortcutIconStore? store)
    {
        _store = store;
        _delay = new Timer(_ =>
        {
            lock (_gate)
                if (!_closed && _rgb.HasValue) Queue();
        });
    }

    internal void Apply(uint? rgb)
    {
        lock (_gate)
        {
            if (_closed || _store == null) return;
            if (rgb == null && _rgb == null && !_running && !_store.HasCache) return;
            _rgb = rgb;
            _delay.Change(Timeout.Infinite, Timeout.Infinite);
            Queue();
        }
    }

    private void Queue()
    {
        _pending = true;
        if (_running) return;
        _running = true;
        var worker = new Thread(Run) { Name = "FluentSnap shortcut icons", IsBackground = true };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    private void Run()
    {
        while (true)
        {
            uint? rgb;
            lock (_gate)
            {
                if (_closed || !_pending) { _running = false; return; }
                _pending = false;
                rgb = _rgb;
            }
            bool success;
            try
            {
                if (rgb.HasValue) Watch();
                else StopWatching();
                success = _store!.Update(rgb);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                success = false;
            }
            if (!success) Failed?.Invoke();
        }
    }

    private void Watch()
    {
        lock (_gate)
            if (_closed || _watchers.Count != 0) return;
        foreach (var (folder, recursive) in _store!.WatchLocations())
        {
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(folder, "*.lnk")
                {
                    IncludeSubdirectories = recursive,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
                };
                watcher.Created += LinkChanged;
                watcher.Renamed += LinkChanged;
                watcher.Changed += LinkChanged;
                watcher.EnableRaisingEvents = true;
                lock (_gate)
                {
                    if (_closed) return;
                    _watchers.Add(watcher);
                    watcher = null;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { System.Diagnostics.Debug.WriteLine(ex); }
            finally { watcher?.Dispose(); }
        }
    }

    private void LinkChanged(object sender, FileSystemEventArgs args)
    {
        if (Path.GetFileName(args.FullPath).StartsWith(ShortcutLink.TempPrefix, StringComparison.OrdinalIgnoreCase))
            return;
        lock (_gate)
            if (!_closed && _rgb.HasValue) _delay.Change(650, Timeout.Infinite);
    }

    private void StopWatching()
    {
        FileSystemWatcher[] watchers;
        lock (_gate)
        {
            watchers = _watchers.ToArray();
            _watchers.Clear();
        }
        foreach (var watcher in watchers) watcher.Dispose();
    }

    public void Dispose()
    {
        lock (_gate) _closed = true;
        _delay.Dispose();
        StopWatching();
    }
}
