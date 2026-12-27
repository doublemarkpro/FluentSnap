using FluentSnap;
using Windows.System;

internal static class HotkeyTests
{
    public static void Run()
    {
        var ctrlAlt = KeyModifiers.Ctrl | KeyModifiers.Alt;
        var region = new KeyChord(ctrlAlt, VirtualKey.A);
        var capture = new KeyChord(ctrlAlt, VirtualKey.S);
        var f8 = new KeyChord(KeyModifiers.None, VirtualKey.F8);
        var f9 = new KeyChord(KeyModifiers.None, VirtualKey.F9);
        Check(region.ToString() == "Ctrl + Alt + A" && f8.ToString() == "F8", "Unexpected hotkey label");
        Check(new KeyChord(KeyModifiers.None, VirtualKey.F12).Validate() != null, "F12 was accepted");
        Check(new KeyChord(KeyModifiers.Shift, VirtualKey.A).Validate() != null, "Would intercept ordinary typing");
        Check(new KeyChord(KeyModifiers.Ctrl, VirtualKey.C).Validate() != null, "Would override copy");
        Console.WriteLine("PASS ValidateShortcut");

        // Model OS reservations without registering a key on the test machine.
        var path = Path.Combine(Path.GetTempPath(), $"FluentSnap-{Guid.NewGuid():N}.json");
        Dictionary<int, KeyChord> active = [];
        HashSet<KeyChord> busy = [region];
        bool Register(int id, KeyChord chord) =>
            !busy.Contains(chord) && !active.ContainsValue(chord) && active.TryAdd(id, chord);
        void Release(int id) => Check(active.Remove(id), "Released an unknown shortcut");
        try
        {
            using (var settings = new HotkeyBindings(path, Register, Release))
            {
                Check(settings.Warning?.Contains(region.ToString()) == true, "Missing startup conflict");
                Check(settings.GetShortcut(HotkeyAction.Region) == "", "Silently assigned a fallback");
                Check(settings.GetShortcut(HotkeyAction.Capture) == capture.ToString(), "Other binding was lost");
                var draft = HotkeyBindings.Defaults();
                draft[HotkeyAction.Region] = capture;
                Check(settings.Check(HotkeyAction.Region, draft) != null && settings.Apply(draft) != null,
                    "Duplicate combination was accepted");
                Check(!File.Exists(path) && active.Count == 3, "Duplicate attempt modified settings");
                Console.WriteLine("PASS WarnAboutShortcutConflicts");

                draft[HotkeyAction.Region] = f8;
                draft[HotkeyAction.Capture] = f9;
                Check(settings.Check(HotkeyAction.Region, draft) == null && active.Count == 3, "Leaked a probe");
                busy.Add(f9);
                Check(settings.Apply(draft) != null, "Did not detect a new OS conflict");
                Check(active.Count == 3 && active.ContainsValue(capture) && !active.ContainsValue(f8), "Rollback failed");
                busy.Clear();
                draft[HotkeyAction.PinClipboard] = null;
                Check(settings.Apply(draft) == null && settings.Warning == null, "Could not retry a conflict");
                Check(active.Count == 3 && !active.ContainsValue(capture), "Superseded hotkeys were not released");
                (draft[HotkeyAction.Region], draft[HotkeyAction.Capture]) = (f9, f8);
                Check(settings.Apply(draft) == null, "Could not exchange two active shortcuts");
                var id = active.Single(pair => pair.Value == f8).Key;
                Check(settings.Resolve((nuint)id) == HotkeyAction.Capture, "Dispatch did not follow the swap");
                Console.WriteLine("PASS ApplyShortcutChangesAtomically");
            }
            Check(active.Count == 0, "Shutdown leaked an OS registration");
            var saved = File.ReadAllText(path);
            busy.UnionWith([f8, f9]);
            using (var startup = new HotkeyBindings(path, Register, Release))
            {
                Check(startup.HasUnavailable && active.Count == 1, "Logon conflicts were not detected");
                var stable = active.Single();
                busy.Remove(f9);
                startup.RegisterMissing();
                Check(startup.HasUnavailable && startup.Warning?.Contains("F8") == true &&
                    startup.GetShortcut(HotkeyAction.Region) == "F9" && active.Count == 2,
                    "Partial retry lost a shortcut or cleared the remaining warning");
                busy.Clear();
                startup.RegisterMissing();
                startup.RegisterMissing();
                Check(!startup.HasUnavailable && startup.Warning == null && active.Count == 3 &&
                    active[stable.Key] == stable.Value && startup.GetShortcut(HotkeyAction.Capture) == "F8" &&
                    startup.GetShortcut(HotkeyAction.PinClipboard) == "" && File.ReadAllText(path) == saved,
                    "A retry changed active registrations, enabled a cleared key or wrote settings");
            }
            Check(active.Count == 0, "Recovered registrations leaked on shutdown");
            Console.WriteLine("PASS RetryLogonShortcutConflicts");
            using (var restored = new HotkeyBindings(path, Register, Release))
            {
                Check(restored.GetShortcut(HotkeyAction.Region) == "F9", "Saved key not restored");
                Check(restored.GetShortcut(HotkeyAction.PinClipboard) == "", "Cleared shortcut was re-enabled");
            }
            File.WriteAllText(path, "{");
            busy.Add(region);
            using (var broken = new HotkeyBindings(path, Register, Release))
            {
                busy.Clear();
                broken.RegisterMissing();
                Check(broken.Warning?.Contains("无法读取") == true && !broken.HasUnavailable &&
                    broken.GetShortcut(HotkeyAction.Region) == region.ToString() && File.ReadAllText(path) == "{",
                    "Recovering a shortcut hid a settings error or replaced corrupt settings");
            }

            // Use a regular file as the parent directory to force an I/O failure.
            using (var readOnly = new HotkeyBindings(Path.Combine(path, "settings.json"), Register, Release))
            {
                var draft = HotkeyBindings.Defaults();
                draft[HotkeyAction.Region] = f8;
                Check(readOnly.Apply(draft) != null && active.ContainsValue(region) && !active.ContainsValue(f8),
                    "Failed persistence lost the working registration");
            }
            Console.WriteLine("PASS RestoreShortcutSettings");
        }
        finally { File.Delete(path); }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
