using Microsoft.UI.Xaml;
using FluentSnap.Updates;

namespace FluentSnap;

public partial class App : Application
{
    private MainWindow? _window;
    private EventWaitHandle? _activation;
    private RegisteredWaitHandle? _wait;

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
        // One hotkey owner per desktop session. Relaunching brings back the tray window.
        _activation = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\FluentSnap.4ADFF253.Activate", out bool first);
        if (!first)
        {
            _activation.Set();
            _activation.Dispose();
            Exit();
            return;
        }
        _window = new MainWindow();
        _window.OnUpdateLaunch(command);
        var dispatcher = _window.DispatcherQueue;
        _wait = ThreadPool.RegisterWaitForSingleObject(_activation, (_, _) =>
            dispatcher.TryEnqueue(_window.Restore), null, Timeout.Infinite, false);
        _window.Closed += (_, _) =>
        {
            _wait.Unregister(null);
            _activation.Dispose();
        };
        _window.Activate();
    }
}
