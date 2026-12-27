using Microsoft.UI.Xaml;
using FluentSnap.Updates;

namespace FluentSnap;

public partial class App : Application
{
    private MainWindow? _window;
    private EventWaitHandle? _activation;
    private RegisteredWaitHandle? _wait;
    private Mutex? _running;

    public App() => InitializeComponent();

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var command = Environment.GetCommandLineArgs();
        if (UpdateProcess.IsInstaller(command))
        {
            try { await Task.Run(() => UpdateProcess.Install(command)); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            finally { Exit(); }
            return;
        }
        bool silent = StartupRegistration.IsSilent(command);
        // A late logon invocation must not disturb a window the user already opened or hid.
        _activation = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\FluentSnap.4ADFF253.Activate", out bool first);
        if (!first)
        {
            if (!silent) _activation.Set();
            _activation.Dispose();
            Exit();
            return;
        }
        // Setup checks for this named object even when the window has never been shown.
        _running = new Mutex(false, @"Local\FluentSnap.4ADFF253.Running");
        _window = new MainWindow();
        _window.OnUpdateLaunch(command);
        var dispatcher = _window.DispatcherQueue;
        _wait = ThreadPool.RegisterWaitForSingleObject(_activation, (_, _) =>
            dispatcher.TryEnqueue(_window.Restore), null, Timeout.Infinite, false);
        _window.Closed += (_, _) =>
        {
            _wait.Unregister(null);
            _activation.Dispose();
            _running.Dispose();
        };
        if (silent) await _window.StartInTrayAsync();
        else _window.Activate();
    }
}
