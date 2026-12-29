using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace FluentSnap;

// The cache belongs to this exact install path. Copies of FluentSnap can
// coexist without taking ownership of one another's icons or shortcuts.
internal sealed class ShortcutIconStore
{
    private const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;
    private readonly string _exe, _asset, _desktop, _programs, _pinned, _cache;
    internal bool HasCache => Directory.Exists(_cache);

    internal static ShortcutIconStore? ForCurrentProcess()
    {
        string? exe = Environment.ProcessPath;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (exe == null || !Path.GetFileName(exe).Equals("FluentSnap.exe", IgnoreCase) ||
            !Path.IsPathFullyQualified(local) || !Path.IsPathFullyQualified(roaming)) return null;
        return new(exe, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Path.Join(roaming, @"Microsoft\Internet Explorer\Quick Launch\User Pinned"),
            Path.Join(local, "FluentSnap", "ShortcutIcons"));
    }

    internal ShortcutIconStore(string exe, string desktop, string programs, string pinned, string cache)
    {
        _exe = Path.GetFullPath(exe);
        _asset = Path.Join(Path.GetDirectoryName(_exe), "Assets", "FluentSnap.ico");
        _desktop = desktop;
        _programs = programs;
        _pinned = pinned;
        byte[] key = SHA256.HashData(Encoding.UTF8.GetBytes(_exe.ToUpperInvariant()));
        _cache = Path.Join(cache, Convert.ToHexString(key.AsSpan(0, 10)));
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void SHChangeNotify(int change, uint flags, string path, nint unused);

    // SHCNE_UPDATEITEM and SHCNF_PATHW | SHCNF_FLUSHNOWAIT for this path only.
    private static void Refresh(string path) => SHChangeNotify(0x2000, 0x2005, path, 0);

    private static bool Matches(string raw, string path)
    {
        string expanded = Environment.ExpandEnvironmentVariables(raw);
        return Path.IsPathFullyQualified(expanded) && Path.GetFullPath(expanded).Equals(path, IgnoreCase);
    }

    // The prefix preserves the original source, even for a newly pinned copy
    // of a themed Start shortcut. Unknown locations are user customizations.
    private string? ManagedSource(string path)
    {
        if (!string.Equals(Path.GetDirectoryName(path), _cache, IgnoreCase)) return null;
        string name = Path.GetFileName(path);
        if (name.Length != 12 || name[1] != '-' || !name.EndsWith(".ico", IgnoreCase) ||
            !uint.TryParse(name.AsSpan(2, 6), NumberStyles.AllowHexSpecifier, null, out _)) return null;
        return name[0] switch { 'd' => "", 'e' => _exe, 'a' => _asset, _ => null };
    }

    private string? Original(string path) => path.Length == 0 ? "" :
        Matches(path, _exe) ? _exe : Matches(path, _asset) ? _asset : ManagedSource(path);

    private bool SafeCache()
    {
        var dir = new DirectoryInfo(_cache);
        return dir.LinkTarget == null && dir.Parent?.LinkTarget == null && dir.Parent?.Parent?.LinkTarget == null;
    }

    private bool Publish(string path, byte[] data)
    {
        if (!SafeCache()) throw new IOException("图标缓存目录不能是链接。");
        Directory.CreateDirectory(_cache);
        var file = new FileInfo(path);
        if (file.LinkTarget != null) throw new IOException("图标文件不能是链接。");
        if (file.Exists && file.Length == data.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(data))
            return false;
        string temp = Path.Join(_cache, Path.GetRandomFileName());
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (stream) stream.Write(data);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
        return true;
    }

    private static bool LocalFolder(string path) => Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\", StringComparison.Ordinal) && Directory.Exists(path) &&
        new DirectoryInfo(path).LinkTarget == null;

    internal IEnumerable<(string Folder, bool Recursive)> WatchLocations()
    {
        if (LocalFolder(_desktop)) yield return (_desktop, false);
        if (LocalFolder(_programs)) yield return (_programs, false);
        if (LocalFolder(_pinned)) yield return (_pinned, true);
        // The shell may only create User Pinned when it receives the first pin.
        else if (Path.GetDirectoryName(_pinned) is { } parent && LocalFolder(parent)) yield return (parent, true);
    }

    internal bool Update(uint? rgb)
    {
        // Apply already skips inactive installs. When turning sync off, links
        // still contain the original source even if the icon cache was deleted.
        bool success = true, changed = false;
        byte[]? artwork = null;
        var icons = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        void UpdateLink(string path)
        {
            bool owned = false;
            try
            {
                var file = new FileInfo(path);
                if (!file.Extension.Equals(".lnk", IgnoreCase) ||
                    file.Name.StartsWith(ShortcutLink.TempPrefix, IgnoreCase) || !file.Exists ||
                    (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.ReadOnly)) != 0 ||
                    file.Length is <= 0 or > 1048576) return;
                using var link = new ShortcutLink(path);
                if (link.IconIndex != 0 || !Matches(link.Target, _exe)) return;
                var source = rgb.HasValue ? Original(link.IconPath) : ManagedSource(link.IconPath);
                if (source == null) return;
                owned = true;
                string desired = source;
                bool repaired = false;
                if (rgb is uint color)
                {
                    char kind = source == "" ? 'd' : source == _exe ? 'e' : 'a';
                    desired = Path.Join(_cache, $"{kind}-{color & 0xFFFFFF:X6}.ico");
                    if (!icons.TryGetValue(desired, out repaired))
                    {
                        repaired = Publish(desired, artwork ??= ThemeIcons.CreateIco(color));
                        icons.Add(desired, repaired);
                        if (repaired) Refresh(desired);
                    }
                }
                if (!desired.Equals(link.IconPath, IgnoreCase))
                {
                    link.SetIcon(desired);
                    changed = true;
                }
                else if (!repaired) return;
                Refresh(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                COMException or ArgumentException or NotSupportedException)
            {
                // Unrelated invalid and inaccessible shell links are common.
                if (owned) success = false;
            }
        }

        void Scan(string dir)
        {
            try
            {
                if (LocalFolder(dir))
                    foreach (string path in Directory.EnumerateFiles(dir, "*.lnk")) UpdateLink(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { success = false; }
        }
        Scan(_desktop);
        Scan(_programs);
        if (LocalFolder(_pinned))
        {
            Scan(Path.Join(_pinned, "TaskBar"));
            var implicitPins = Path.Join(_pinned, "ImplicitAppShortcuts");
            if (LocalFolder(implicitPins))
                foreach (string group in Directory.EnumerateDirectories(implicitPins)) Scan(group);
        }
        if (success && changed && LocalFolder(_cache) && SafeCache())
        {
            // Keep recent colors available for outstanding Explorer requests.
            var old = new DirectoryInfo(_cache).EnumerateFiles("*.ico")
                .Where(f => ManagedSource(f.FullName) != null && f.LinkTarget == null && !icons.ContainsKey(f.FullName))
                .OrderByDescending(f => f.LastWriteTimeUtc).Skip(6);
            foreach (var file in old)
                try { file.Delete(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return success;
    }
}
