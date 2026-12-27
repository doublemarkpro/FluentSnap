using FluentSnap;
using Microsoft.Win32;

internal static class StartupRegistrationTests
{
    internal static void Run()
    {
        const string exe = @"C:\路径 有空格\FluentSnap.exe";
        Check(StartupRegistration.IsSilent([exe, "--startup"]));
        foreach (var args in new string[][] { [exe], [exe, "startup"], [exe, "--startup", "extra"],
            [exe, "--update-started", "id", "1"], [exe, "--apply-update", "2"], [] })
            Check(!StartupRegistration.IsSilent(args));
        Console.WriteLine("PASS SilentOnlyOnStartup");

        Check(StartupRegistration.Command(exe) == $"\"{exe}\" --startup");
        foreach (string bad in new[] { "FluentSnap.exe", @"C:\test\other.exe",
            "C:\\test\"\\FluentSnap.exe", @"C:\" + new string('a', 252) + @"\FluentSnap.exe" })
        {
            try
            {
                StartupRegistration.Command(bad);
                throw new Exception("Invalid startup path accepted");
            }
            catch (InvalidOperationException) { }
        }
        Console.WriteLine("PASS StartupCommandQuotingAndLength");

        // Exercise REG_SZ handling in a fresh isolated key, never the actual Run key.
        string subkey = @"Software\FluentSnap-Test-" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(subkey);
            Check(!StartupRegistration.Matches(key, exe));
            StartupRegistration.Set(key, exe, true);
            Check(key.GetValueKind("FluentSnap") == RegistryValueKind.String);
            Check(StartupRegistration.Matches(key, exe.ToLowerInvariant()));
            StartupRegistration.Set(key, exe, true);
            Check(key.ValueCount == 1);
            StartupRegistration.Set(key, @"D:\other\FluentSnap.exe", false);
            Check(StartupRegistration.Matches(key, exe));
            StartupRegistration.Set(key, exe, false);
            StartupRegistration.Set(key, exe, false);
            Check(key.ValueCount == 0);
            Console.WriteLine("PASS StartupPreferenceAndOtherInstall");
        }
        finally { Registry.CurrentUser.DeleteSubKey(subkey, throwOnMissingSubKey: false); }
    }

    private static void Check(bool value)
    {
        if (!value) throw new InvalidOperationException("Unexpected sign-in launch registration");
    }
}
