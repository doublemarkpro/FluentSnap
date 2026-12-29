using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;

namespace FluentSnap;

// Read a raw Shell link on an STA without resolving or running its target.
// Keep the existing object and its shell properties, including pin identity.
internal sealed class ShortcutLink : IDisposable
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int count, nint findData, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int count);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int count);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int count);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out ushort key);
        void SetHotkey(ushort key);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int count, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
    }

    internal const string TempPrefix = ".fluentsnap-";
    private readonly IShellLinkW _link;
    private readonly string _path;
    private readonly byte[] _revision;
    internal string Target { get; }
    internal string IconPath { get; }
    internal int IconIndex { get; }

    internal ShortcutLink(string path)
    {
        _path = path;
        using var original = File.OpenRead(path);
        _revision = SHA256.HashData(original);
        _link = (IShellLinkW)new ShellLink();
        try
        {
            ((IPersistFile)_link).Load(path, 0x40); // STGM_READ | STGM_SHARE_DENY_NONE
            var buffer = new StringBuilder(32768);
            _link.GetPath(buffer, buffer.Capacity, 0, 4); // SLGP_RAWPATH
            Target = buffer.ToString();
            buffer.Clear();
            _link.GetIconLocation(buffer, buffer.Capacity, out int index);
            IconPath = buffer.ToString();
            IconIndex = index;
        }
        catch { Dispose(); throw; }
    }

    private (string Arguments, string WorkingDirectory) LaunchOptions()
    {
        var buffer = new StringBuilder(32768);
        _link.GetArguments(buffer, buffer.Capacity);
        var arguments = buffer.ToString();
        buffer.Clear();
        _link.GetWorkingDirectory(buffer, buffer.Capacity);
        return (arguments, buffer.ToString());
    }

    internal void SetIcon(string path)
    {
        // Keep relative paths valid and preserve the old link if a save,
        // readback or rename fails. Do not overwrite a concurrent user edit.
        var options = LaunchOptions();
        string temp = Path.Join(Path.GetDirectoryName(_path), $"{TempPrefix}{Guid.NewGuid():N}.lnk");
        using (File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        try
        {
            _link.SetIconLocation(path, 0);
            ((IPersistFile)_link).Save(temp, false);
            using (var saved = new ShortcutLink(temp))
                if (!Target.Equals(saved.Target, StringComparison.OrdinalIgnoreCase) ||
                    !path.Equals(saved.IconPath, StringComparison.OrdinalIgnoreCase) ||
                    saved.IconIndex != 0 || saved.LaunchOptions() != options)
                    throw new InvalidDataException("快捷方式校验失败，已保留原文件。");

            using var current = File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (!_revision.AsSpan().SequenceEqual(SHA256.HashData(current)))
                throw new IOException("快捷方式已被其他程序修改，未覆盖。");
            File.Replace(temp, _path, null);
        }
        finally { File.Delete(temp); }
    }

    public void Dispose() => Marshal.FinalReleaseComObject(_link);
}
