using Microsoft.Win32;
using System.Security;

namespace FluentSnap;

// An unpackaged install has no StartupTask registration. Keep one per-user
// entry and always launch the same executable that owns this preference.
internal static class StartupRegistration
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "FluentSnap";
    private const string Flag = "--startup";

    internal static bool IsSilent(string[] command) => command is [_, Flag];

    internal static string Command(string executable)
    {
        if (string.IsNullOrEmpty(executable) || !Path.IsPathFullyQualified(executable) ||
            executable.IndexOfAny(['"', '\r', '\n', '\0']) >= 0 ||
            !string.Equals(Path.GetFileName(executable), "FluentSnap.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请从完整的 FluentSnap 程序目录启动后再设置。");
        string value = $"\"{executable}\" {Flag}";
        if (value.Length > 260) throw new InvalidOperationException("程序路径过长，请将 FluentSnap 移至较短的路径后再试。");
        return value;
    }

    internal static bool Matches(RegistryKey? run, string executable) =>
        run?.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string value &&
        string.Equals(value, Command(executable), StringComparison.OrdinalIgnoreCase);

    internal static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Run);
            return Matches(key, Environment.ProcessPath ?? "");
        }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    internal static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run, writable: true);
            Set(key, Environment.ProcessPath ?? "", enabled);
        }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("无法更改开机自启动，请检查当前用户的启动应用权限。", ex);
        }
    }

    internal static void Set(RegistryKey key, string executable, bool enabled)
    {
        if (enabled)
            key.SetValue(Name, Command(executable), RegistryValueKind.String);
        else if (Matches(key, executable))
            key.DeleteValue(Name, throwOnMissingValue: false);
        if (Matches(key, executable) != enabled)
            throw new InvalidOperationException("开机自启动设置未保存，请重试。");
    }
}
