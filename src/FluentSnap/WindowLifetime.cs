using System.Text.Json;

namespace FluentSnap;

internal enum CloseAction { HideToTray, Minimize, RequestQuit }

// Keep the close preference separate from shortcut assignments. The main HWND
// owns the hotkeys and must survive every hide/minimize operation.
internal sealed record WindowLifetime
{
    public bool CloseToTray { get; init; } = true;

    internal static CloseAction OnClose(bool keepRunning, bool trayAvailable) =>
        !keepRunning ? CloseAction.RequestQuit :
        trayAvailable ? CloseAction.HideToTray : CloseAction.Minimize;

    internal static bool NeedsTaskbarFallback(bool trayReady, bool visible, bool busy) =>
        !trayReady && !visible && !busy;

    internal static bool NeedsExport(bool modified, uint copiedSequence, uint currentSequence) =>
        modified && (copiedSequence == 0 || copiedSequence != currentSequence);

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FluentSnap", "window.json");

    internal static WindowLifetime Parse(string json) =>
        JsonSerializer.Deserialize<WindowLifetime>(json) ?? throw new JsonException();

    internal static WindowLifetime Load(out string? warning)
    {
        warning = null;
        try
        {
            return File.Exists(SettingsPath) ? Parse(File.ReadAllText(SettingsPath)) : new WindowLifetime();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = "无法读取窗口设置，关闭时将收至托盘。";
            return new WindowLifetime();
        }
    }

    internal bool TrySave()
    {
        string path = SettingsPath, temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}
