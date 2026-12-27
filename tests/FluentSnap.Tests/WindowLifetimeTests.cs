using System.Text.Json;
using FluentSnap;

internal static class WindowLifetimeTests
{
    internal static void Run()
    {
        var defaults = new WindowLifetime();
        Check(defaults.CloseToTray && WindowLifetime.Parse("{}").CloseToTray,
            "Closing should keep the app running by default");
        foreach (bool choice in new[] { false, true })
        {
            var settings = defaults with { CloseToTray = choice };
            Check(WindowLifetime.Parse(JsonSerializer.Serialize(settings)) == settings,
                "Close behavior did not survive a settings round trip");
        }
        Console.WriteLine("PASS ClosePreferenceRoundTrip");

        Check(WindowLifetime.OnClose(defaults.CloseToTray, true) == CloseAction.HideToTray,
            "Closing should preserve the hotkey HWND even with no pinned images");
        Check(WindowLifetime.OnClose(defaults.CloseToTray, false) == CloseAction.Minimize,
            "A missing tray icon must not make the app unreachable");
        foreach (bool ready in new[] { false, true })
            Check(WindowLifetime.OnClose(false, ready) == CloseAction.RequestQuit,
                "An explicit exit should always request the normal quit checks");
        Console.WriteLine("PASS CloseKeepsHotkeysUntilExplicitExit");

        Check(WindowLifetime.NeedsTaskbarFallback(false, false, false),
            "A hidden idle app should fall back to the taskbar after a shell failure");
        Check(!WindowLifetime.NeedsTaskbarFallback(false, false, true),
            "A shell restart must not make the app visible during capture");
        Check(!WindowLifetime.NeedsTaskbarFallback(false, true, false),
            "An existing foreground window should not minimize itself");
        Check(!WindowLifetime.NeedsTaskbarFallback(true, false, false),
            "Successful tray restoration should leave the window hidden");
        Console.WriteLine("PASS TrayRestartFallback");

        Check(!WindowLifetime.NeedsExport(false, 0, 0), "A saved image should not prompt");
        Check(WindowLifetime.NeedsExport(true, 0, 0), "A missing clipboard sequence is not an export");
        Check(!WindowLifetime.NeedsExport(true, 7, 7), "An unchanged copied image is still available");
        Check(WindowLifetime.NeedsExport(true, 7, 8), "Replacing the clipboard must restore the prompt");
        Console.WriteLine("PASS UnsavedMarksBeforeQuit");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
