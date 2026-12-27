using System.Buffers;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace FluentSnap.Updates;

// The caller authenticates the manifest and owns the private staging and backup directories.
internal static class PackageInstaller
{
    private const int MaxEntries = 4096;
    private const long MaxFile = 384L << 20, MaxTotal = 768L << 20;
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly char[] InvalidChars = Path.GetInvalidFileNameChars();

    public static void Prepare(ReleasePackage package, bool delta, string archive, string install,
        string stage, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        install = Absolute(install);
        stage = Absolute(stage);
        archive = Absolute(archive);
        var catalog = new Catalog(package, install, stage, archive);
        var asset = delta
            ? package.Delta is { } d ? new FileEntry(d.Name, d.Size, d.Sha256) : throw new InvalidDataException("无增量包。")
            : package.Full;
        Validate(asset);
        using var input = Open(archive);
        Require(input.Length == asset.Size && Verify(input, asset, token), "更新包大小或 SHA-256 校验失败。");
        input.Position = 0;
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        Require(zip.Entries.Count <= MaxEntries, "压缩包条目过多。");
        EmptyDirectory(stage);
        var seen = new HashSet<string>(Names);
        var prefix = delta ? "" : package.Id + "/";
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var path = entry.FullName.Replace('\\', '/');
            bool folder = path.EndsWith('/');
            int type = (entry.ExternalAttributes >> 16) & 0xf000;
            var attributes = (FileAttributes)entry.ExternalAttributes;
            Require(!entry.IsEncrypted && (type == 0 || type == (folder ? 0x4000 : 0x8000)) &&
                (attributes & (FileAttributes.Device | FileAttributes.ReparsePoint)) == 0 &&
                (folder || !attributes.HasFlag(FileAttributes.Directory)), "压缩包含链接、加密或特殊条目。");
            Require(path.StartsWith(prefix, StringComparison.Ordinal) && seen.Add(path), "压缩包目录不符或条目重复。");
            var name = path[prefix.Length..];
            if (folder)
            {
                Require(entry.Length == 0 && (name.Length == 0 || catalog.Folders.Contains(name[..^1])),
                    "压缩包含未声明的目录。");
                continue;
            }
            if (!catalog.Files.TryGetValue(name, out var file) || entry.Length != file.Size)
                throw new InvalidDataException($"压缩包文件不在清单中或长度不符：{name}");
            using var source = entry.Open();
            CopyVerified(source, Path.Combine(stage, file.Name), file, token);
        }

        foreach (var file in catalog.Files.Values)
        {
            if (seen.Contains(prefix + file.Name)) continue;
            token.ThrowIfCancellationRequested();
            Require(delta, $"完整包缺少文件：{file.Name}");
            var path = Path.Combine(install, file.Name);
            Require(Exists(path, false), $"本机缺少增量更新所需文件：{file.Name}");
            using var source = Open(path);
            CopyVerified(source, Path.Combine(stage, file.Name), file, token);
        }
        VerifyStage(catalog, stage, token);
    }

    public static void Apply(ReleasePackage package, string install, string stage, string backup, Func<bool> startAndConfirm)
    {
        ArgumentNullException.ThrowIfNull(startAndConfirm);
        install = Absolute(install);
        stage = Absolute(stage);
        backup = Absolute(backup);
        var catalog = new Catalog(package, install, stage, backup);
        VerifyStage(catalog, stage, default);
        EmptyDirectory(backup);
        var undo = new Stack<Action>();
        try
        {
            // Stage may be running this very updater. Leave every staged file in place.
            var pending = Path.Combine(backup, Path.GetRandomFileName());
            foreach (var file in catalog.Files.Values)
            {
                var target = Path.Combine(install, file.Name);
                bool exists = Exists(target, false);
                if (exists && Matches(target, file)) continue;
                using (var source = Open(Path.Combine(stage, file.Name)))
                    CopyVerified(source, pending, file, default);
                EnsureFolder(Path.GetDirectoryName(target)!, undo);
                if (exists)
                {
                    var saved = Path.Combine(backup, file.Name);
                    EnsureFolder(Path.GetDirectoryName(saved)!);
                    Require(Exists(target, false), $"安装文件已变化：{file.Name}");
                    // ReplaceFile can fail after the existing file has moved to backup.
                    bool committed = false;
                    undo.Push(() => { if (committed || Exists(saved, false)) Restore(saved, target); });
                    File.Replace(pending, target, saved);
                    committed = true;
                }
                else
                {
                    File.Move(pending, target);
                    undo.Push(() => { if (Exists(target, false)) File.Delete(target); });
                }
            }

            foreach (var file in catalog.Removed)
            {
                var target = Path.Combine(install, file.Name);
                if (!Exists(target, false) || !Matches(target, file)) continue;
                var saved = Path.Combine(backup, file.Name);
                EnsureFolder(Path.GetDirectoryName(saved)!);
                File.Move(target, saved);
                undo.Push(() => Restore(saved, target));
                // Never commit the removal if the file changed between verification and the move.
                Require(Matches(saved, file), $"待移除文件已变化：{file.Name}");
            }
            if (!startAndConfirm()) throw new IOException("新版未能正常启动。");
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> { failure };
            while (undo.TryPop(out var action))
            {
                try { action(); }
                catch (Exception error) { errors.Add(error); }
            }
            if (errors.Count > 1)
                throw new AggregateException($"更新失败，未能完整还原。请保留备份目录：{backup}", errors);
            throw new IOException($"更新失败，已还原原版本。{failure.Message}", failure);
        }
    }

    private static void Restore(string saved, string target)
    {
        Require(Exists(saved, false), $"缺少回滚备份：{saved}");
        Exists(target, false); // Reject a redirect inserted during the application launch.
        File.Move(saved, target, overwrite: true);
    }

    private static void VerifyStage(Catalog catalog, string root, CancellationToken token)
    {
        Require(Exists(root, true), "待安装目录不存在。");
        var pending = new Dictionary<string, FileEntry>(catalog.Files, Names);
        var folders = new HashSet<string>(catalog.Folders, Names);
        void Visit(string folder)
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                token.ThrowIfCancellationRequested();
                var name = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (folders.Remove(name) && Exists(path, true)) Visit(path);
                else
                {
                    Require(pending.Remove(name, out var file) && Matches(path, file, token),
                        $"待安装目录含意外文件或内容已变化：{name}");
                }
            }
        }
        Visit(root);
        Require(pending.Count == 0, "待安装目录缺少清单中的文件。");
    }

    private static bool Matches(string path, FileEntry file, CancellationToken token = default)
    {
        using var input = Open(path);
        return input.Length == file.Size && Verify(input, file, token);
    }

    private static void CopyVerified(Stream source, string target, FileEntry file, CancellationToken token)
    {
        EnsureFolder(Path.GetDirectoryName(target)!);
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Require(Verify(source, file, token, output), $"文件大小或 SHA-256 校验失败：{file.Name}");
    }

    private static bool Verify(Stream input, FileEntry file, CancellationToken token, Stream? output = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long remaining = file.Size;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining + 1));
                if (read > remaining) return false;
                if (read == 0) break;
                hash.AppendData(buffer, 0, read);
                output?.Write(buffer, 0, read);
                remaining -= read;
            }
            return remaining == 0 && Names.Equals(Convert.ToHexString(hash.GetHashAndReset()), file.Sha256);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private sealed class Catalog
    {
        public readonly Dictionary<string, FileEntry> Files = new(Names);
        public readonly HashSet<string> Folders = new(Names);
        public readonly FileEntry[] Removed;

        public Catalog(ReleasePackage package, string install, string stage, string other)
        {
            Require(Exists(install, true) && !Inside(install, stage) && !Inside(install, other) &&
                !Inside(stage, other) && !Inside(other, stage), "工作目录和安装目录冲突。");
            CheckName(package.Id);
            Require(!package.Id.Contains('/'), "包标识无效。");
            Removed = package.Delta?.Removed ?? [];
            Require(package.Files.Length is > 0 and <= MaxEntries && Removed.Length <= MaxEntries,
                "清单文件数量超出限制。");
            var names = new HashSet<string>(Names);
            var parents = new HashSet<string>(Names);
            void Index(FileEntry[] entries, bool remove)
            {
                long total = 0;
                foreach (var file in entries)
                {
                    Validate(file);
                    CheckName(file.Name);
                    total += file.Size;
                    Require(total <= MaxTotal, "更新文件总大小超出限制。");
                    var target = Path.Combine(install, file.Name);
                    Require(!Inside(target, stage) && !Inside(stage, target) && !Inside(target, other) &&
                        !Inside(other, target) && names.Add(file.Name), "清单路径重复或占用了更新工作目录。");
                    if (!remove) Files.Add(file.Name, file);
                    for (int i = file.Name.IndexOf('/'); i >= 0; i = file.Name.IndexOf('/', i + 1))
                    {
                        var folder = file.Name[..i];
                        parents.Add(folder);
                        if (!remove) Folders.Add(folder);
                    }
                }
            }
            Index(package.Files, remove: false);
            Index(Removed, remove: true);
            Require(!parents.Overlaps(names), "清单目录和文件重名。");
        }
    }

    private static void Validate(FileEntry file) =>
        Require(file is { Name.Length: > 0, Size: >= 0 and <= MaxFile, Sha256.Length: 64 } && file.Sha256.All(char.IsAsciiHexDigit),
            "文件大小或 SHA-256 格式无效。");

    private static void CheckName(string name)
    {
        Require(name.Length is > 0 and <= 512 && !name.StartsWith(".fluentsnap-update-", StringComparison.OrdinalIgnoreCase),
            "更新路径无效。");
        foreach (string part in name.Split('/'))
        {
            // Trailing spaces/dots, device names, ADS and DOS short aliases can resolve to other files.
            var stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            bool device = stem is "CON" or "AUX" or "PRN" or "NUL" or "CONIN$" or "CONOUT$" ||
                (stem.Length == 4 && (stem[..3] is "COM" or "LPT") && "0123456789¹²³".Contains(stem[3]));
            Require(part.Length is > 0 and <= 255 && !device && !part.EndsWith('.') && !part.EndsWith(' ') &&
                !part.Contains('~') && part.IndexOfAny(InvalidChars) < 0, $"不安全的更新路径：{name}");
        }
    }

    private static string Absolute(string path)
    {
        Require(Path.IsPathFullyQualified(path) && !path.AsSpan(2).Contains(':') &&
            !path.StartsWith(@"\\?\") && !path.StartsWith(@"\\.\"), "需要有效的本地绝对路径。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    private static bool Inside(string path, string parent)
    {
        var relative = Path.GetRelativePath(parent, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(@"..\", StringComparison.Ordinal);
    }

    private static void EmptyDirectory(string path)
    {
        EnsureFolder(path);
        Require(!Directory.EnumerateFileSystemEntries(path).Any(), "更新工作目录必须为空。");
    }

    private static void EnsureFolder(string path, Stack<Action>? undo = null)
    {
        if (Exists(path, true)) return;
        EnsureFolder(Path.GetDirectoryName(path)!, undo);
        Directory.CreateDirectory(path);
        undo?.Push(() =>
        {
            if (Exists(path, true) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
        });
    }

    private static bool Exists(string path, bool directory)
    {
        // File.Exists alone hides access errors and also follows junctions in ancestor directories.
        if (Path.GetDirectoryName(path) is { } parent && !Exists(parent, true)) return false;
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        Require((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) == 0 &&
            attributes.HasFlag(FileAttributes.Directory) == directory, $"路径包含链接或类型不符：{path}");
        return true;
    }

    private static FileStream Open(string path)
    {
        Require(Exists(path, false), $"文件不存在：{path}");
        var stream = File.OpenRead(path);
        try
        {
            Require(GetFileInformationByHandleEx(stream.SafeFileHandle, 1, out var info, Marshal.SizeOf<FileStandardInfo>())
                && info.NumberOfLinks == 1, $"文件是硬链接或无法核实链接数：{path}");
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileStandardInfo
    {
        public long AllocationSize, EndOfFile;
        public uint NumberOfLinks;
        public byte DeletePending, Directory;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass,
        out FileStandardInfo info, int size);

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }
}
