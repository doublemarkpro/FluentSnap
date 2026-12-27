using System.Text.Json;
using System.Text.Json.Serialization;
using Windows.System;

namespace FluentSnap;

internal enum HotkeyAction { Region, Capture, PinClipboard, TogglePins }

// These values match MOD_ALT, MOD_CONTROL and MOD_SHIFT in RegisterHotKey.
[Flags]
internal enum KeyModifiers : uint { None = 0, Alt = 1, Ctrl = 2, Shift = 4 }

internal readonly record struct KeyChord(KeyModifiers Modifiers, VirtualKey Key)
{
    public static readonly VirtualKey[] SupportedKeys =
    [
        .. Enumerable.Range('A', 26).Select(k => (VirtualKey)k),
        .. Enumerable.Range('0', 10).Select(k => (VirtualKey)k),
        .. Enumerable.Range((int)VirtualKey.F1, 24).Select(k => (VirtualKey)k).Where(k => k != VirtualKey.F12),
        VirtualKey.Snapshot, VirtualKey.Pause, VirtualKey.Insert, VirtualKey.Home, VirtualKey.End,
        .. Enumerable.Range((int)VirtualKey.NumberPad0, 10).Select(k => (VirtualKey)k)
    ];

    public string? Validate()
    {
        if (Key == VirtualKey.F12) return "F12 由系统保留，请换一个按键。";
        if (!SupportedKeys.Contains(Key) || (uint)Modifiers > 7)
            return "请选择字母、数字、功能键或手动列表中的按键。";
        if ((Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt)) == 0 &&
            Key is not (>= VirtualKey.F1 and <= VirtualKey.F24 or VirtualKey.Snapshot or VirtualKey.Pause))
            return "请同时按住 Ctrl 或 Alt，或直接使用功能键。";
        if (Modifiers == KeyModifiers.Alt && Key == VirtualKey.F4 ||
            Modifiers == KeyModifiers.Ctrl && Key is VirtualKey.C or VirtualKey.N or VirtualKey.O
            or VirtualKey.P or VirtualKey.S or VirtualKey.T or VirtualKey.L or VirtualKey.V or VirtualKey.Y or VirtualKey.Z
            or VirtualKey.Number0 or VirtualKey.NumberPad0)
            return $"{this} 已用于窗口内操作，请换一个组合。";
        return null;
    }

    public static string KeyName(VirtualKey key) => key switch
    {
        >= VirtualKey.Number0 and <= VirtualKey.Number9 => ((char)key).ToString(),
        >= VirtualKey.NumberPad0 and <= VirtualKey.NumberPad9 => $"Num {(int)key - (int)VirtualKey.NumberPad0}",
        VirtualKey.Snapshot => "PrtSc",
        _ => key.ToString()
    };

    public override string ToString() =>
        (Modifiers.HasFlag(KeyModifiers.Ctrl) ? "Ctrl + " : "") +
        (Modifiers.HasFlag(KeyModifiers.Alt) ? "Alt + " : "") +
        (Modifiers.HasFlag(KeyModifiers.Shift) ? "Shift + " : "") + KeyName(Key);
}

// Track requested bindings separately from successful OS registrations. A busy
// shortcut stays visible for correction and never silently changes to another key.
internal sealed class HotkeyBindings : IDisposable
{
    private const int ProbeId = 0x46ff;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<HotkeyAction>(), new JsonStringEnumConverter<KeyModifiers>(),
            new JsonStringEnumConverter<VirtualKey>() }
    };
    private readonly string _path;
    private readonly Func<int, KeyChord, bool> _register;
    private readonly Action<int> _release;
    private readonly Dictionary<KeyChord, int> _active = [];
    private string? _readWarning;
    public static readonly HotkeyAction[] Actions = Enum.GetValues<HotkeyAction>();
    public IReadOnlyDictionary<HotkeyAction, KeyChord?> Requested { get; private set; }
    public string? Warning { get; private set; }
    internal bool HasUnavailable { get; private set; }

    public static string Label(HotkeyAction action) => action switch
    {
        HotkeyAction.Region => "区域截图",
        HotkeyAction.Capture => "按当前模式截图",
        HotkeyAction.PinClipboard => "剪贴板贴图",
        HotkeyAction.TogglePins => "隐藏或显示贴图",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    public static Dictionary<HotkeyAction, KeyChord?> Defaults() => new()
    {
        [HotkeyAction.Region] = new(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.A),
        [HotkeyAction.Capture] = new(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.S),
        [HotkeyAction.PinClipboard] = new(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.P),
        [HotkeyAction.TogglePins] = new(KeyModifiers.Ctrl | KeyModifiers.Alt, VirtualKey.H)
    };

    public HotkeyBindings(string path, Func<int, KeyChord, bool> register, Action<int> release)
    {
        _path = path;
        _register = register;
        _release = release;
        Requested = Defaults();
        try
        {
            if (File.Exists(path))
            {
                var saved = JsonSerializer.Deserialize<Dictionary<HotkeyAction, KeyChord?>>(File.ReadAllText(path), JsonOptions);
                if (saved == null || saved.Count != Actions.Length || !Actions.All(saved.ContainsKey))
                    throw new JsonException();
                Requested = saved;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _readWarning = "无法读取快捷键设置，当前使用默认值。";
        }
        RegisterMissing();
    }

    // Retry only valid, requested chords that were unavailable at logon.
    // Existing registrations retain their IDs and no settings are written.
    internal void RegisterMissing()
    {
        Warning = _readWarning;
        HasUnavailable = false;
        foreach (var action in Actions)
        {
            if (Requested[action] is not { } chord) continue;
            string? issue = Validate(action, Requested);
            if (issue == null && !_active.ContainsKey(chord) && !Add(chord))
            {
                HasUnavailable = true;
                issue = Occupied(chord);
            }
            if (issue != null) Warning ??= issue;
        }
    }

    public string GetShortcut(HotkeyAction action) =>
        Requested[action] is { } chord && _active.ContainsKey(chord) ? chord.ToString() : "";

    public HotkeyAction? Resolve(nuint id)
    {
        foreach (var action in Actions)
            if (Requested[action] is { } chord && _active.TryGetValue(chord, out int match) && id == (nuint)match)
                return action;
        return null;
    }

    private static string Occupied(KeyChord chord) => $"{chord} 已被占用或系统保留，请更改快捷键。";

    private static string? Validate(HotkeyAction action, IReadOnlyDictionary<HotkeyAction, KeyChord?> draft)
    {
        if (draft[action] is not { } chord) return null;
        if (chord.Validate() is { } message) return message;
        foreach (var other in Actions)
            if (action != other && draft[other] == chord)
                return $"{chord} 不能同时用于「{Label(action)}」和「{Label(other)}」。";
        return null;
    }

    public string? Check(HotkeyAction action, IReadOnlyDictionary<HotkeyAction, KeyChord?> draft)
    {
        if (Validate(action, draft) is { } issue) return issue;
        if (draft[action] is not { } chord || _active.ContainsKey(chord)) return null;
        if (!_register(ProbeId, chord)) return Occupied(chord);
        _release(ProbeId);
        return null;
    }

    private bool Add(KeyChord chord)
    {
        int id = 0x4640;
        while (_active.ContainsValue(id)) id++;
        if (!_register(id, chord)) return false;
        _active.Add(chord, id);
        return true;
    }

    private void RemoveUnused(HashSet<KeyChord> keep)
    {
        foreach (var (chord, id) in _active.ToArray())
        {
            if (keep.Contains(chord)) continue;
            _release(id);
            _active.Remove(chord);
        }
    }

    public string? Apply(Dictionary<HotkeyAction, KeyChord?> draft)
    {
        foreach (var action in Actions)
            if (Validate(action, draft) is { } issue) return issue;

        // Reuse unchanged chords, including swaps. Keep all previous reservations
        // until both the new reservations and the atomic file replacement succeed.
        var keep = _active.Keys.ToHashSet();
        string? temporary = null;
        try
        {
            foreach (var action in Actions)
                if (draft[action] is { } chord && !_active.ContainsKey(chord) && !Add(chord))
                    return Occupied(chord);

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            temporary = $"{_path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(draft, JsonOptions));
            File.Move(temporary, _path, true);
            temporary = null;
            Requested = new Dictionary<HotkeyAction, KeyChord?>(draft);
            keep = draft.Values.OfType<KeyChord>().ToHashSet();
            HasUnavailable = false;
            Warning = _readWarning = null;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "无法保存快捷键，原设置已保留。请检查本地应用数据目录的写入权限。";
        }
        finally
        {
            RemoveUnused(keep);
            if (temporary != null)
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    public void Dispose()
    {
        foreach (int id in _active.Values) _release(id);
        _active.Clear();
    }
}
