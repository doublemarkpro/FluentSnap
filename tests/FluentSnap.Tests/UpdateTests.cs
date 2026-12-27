using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FluentSnap.Updates;

internal static class UpdateTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static async Task RunAsync()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        string id = ReleaseClient.Lite;
        string sha = new('A', 64);
        FileEntry[] files = new[] {"FluentSnap.exe", "FluentSnap.dll", "MainWindow.xbf" }
            .Select(name => new FileEntry(name, 100, sha)).ToArray();
        var p = new ReleasePackage(id, new(id + ".zip", 1000, sha), files,
            new("1.9.0", id + "-from-1.9.0.zip", 90, sha, []));
        byte[] Serialize(ReleasePackage pack, string version = "1.10.0") =>
            JsonSerializer.SerializeToUtf8Bytes(new UpdateManifest(1, version, [pack]), JsonSerializerOptions.Web);
        byte[] Sign(byte[] bytes) => key.SignData(bytes, HashAlgorithmName.SHA256);
        byte[] original = Serialize(p);
        var sig = Sign(original);
        var verified = ReleaseClient.Verify(original, sig, id, pub);
        Check(verified.Version > new Version(1, 9, 0) && verified.Increment(new Version(1, 9, 0))?.Size == 90,
            "Semantic version or delta selection failed");
        Check(verified.Increment(new Version(1, 8, 0)) == null, "Incorrect delta base");
        void Reject(byte[] manifest, byte[]? signature = null, string? other = null)
        {
            try { ReleaseClient.Verify(manifest, signature ?? Sign(manifest), other ?? id, pub); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("Accepted invalid metadata");
        }
        Reject([..original, 32], sig);
        Reject(original, sig[..^1]);
        Reject(Serialize(p, "1.10.0-beta"));
        Reject(Serialize(p with { Full = p.Full with { Name = "../test.zip" } }));
        Reject(Serialize(p with { Delta = p.Delta! with { From = "1.11.0" } }));
        Reject(original, sig, ReleaseClient.Portable);
        Console.WriteLine("PASS ReleaseSignatureVersionAndEdition");

        using var http = new HttpClient(new Handler(path => path switch
        {
            "latest/download/updates.json" => original,
            "latest/download/updates.sig" => sig,
            _ => throw new InvalidOperationException(path)
        }));
        var client = new ReleaseClient(http, pub);
        var latest = await client.CheckAsync(id, default);
        try
        {
            await client.PrepareAsync(latest, latest.Version, "", "", new Progress<DownloadProgress>(), default);
            throw new InvalidOperationException("Attempted a reinstall");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("相同")) { }
        try
        {
            await client.CheckAsync(id, new CancellationToken(true));
            throw new InvalidOperationException("Cancellation ignored");
        }
        catch (OperationCanceledException) { }
        Console.WriteLine("PASS ReleaseDiscoveryCancellationAndDowngradeGuard");

        await CheckProgressAsync(latest);
        Console.WriteLine("PASS DownloadProgressAndFallback");
    }

    // Report synchronously so all observations are complete when PrepareAsync returns.
    private sealed class ProgressLog : List<DownloadProgress>, IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => Add(value);
    }

    private static async Task CheckProgressAsync(SignedRelease release)
    {
        var current = new Version(1, 9, 0);
        var patch = release.Increment(current)!;
        var full = release.Package.Full;
        ProgressLog log = [];
        using var http = new HttpClient(new Handler(path =>
        {
            bool incremental = path.EndsWith(patch.Name, StringComparison.Ordinal);
            var asset = incremental ? patch : full;
            Check(log[^1] == new DownloadProgress(UpdatePhase.Download, incremental, 0, asset.Size),
                "Package type and size must be reported before the first byte");
            // Equal-length invalid data reaches verification and triggers fallback.
            return new byte[asset.Size];
        }));
        var root = Directory.CreateTempSubdirectory("FluentSnap.Progress.");
        try
        {
            var work = root.CreateSubdirectory("work");
            await new ReleaseClient(http).PrepareAsync(release, current, root.FullName, work.FullName, log, default);
            throw new InvalidOperationException("Accepted invalid download");
        }
        catch (InvalidDataException) { }
        finally { root.Delete(true); }

        Check(log.SequenceEqual([
            new(UpdatePhase.Download, true, 0, patch.Size),
            new(UpdatePhase.Download, true, patch.Size, patch.Size),
            new(UpdatePhase.Verify, true, patch.Size, patch.Size),
            new(UpdatePhase.Download, false, 0, full.Size),
            new(UpdatePhase.Download, false, full.Size, full.Size),
            new(UpdatePhase.Verify, false, full.Size, full.Size)
        ]), "Missing or stale progress after delta fallback");
        Check(default(DownloadProgress).Percent == 0 &&
            new DownloadProgress(UpdatePhase.Download, true, 1, 4).Percent == 25 &&
            log[^1].Percent == 100, "Invalid progress percentage");
    }

    // Exercise real signed archives against isolated copies of a previous
    // release. No shortcuts, GUI, clipboard or installed files are touched.
    internal static async Task VerifyPackagesAsync(string source, string previous)
    {
        foreach (string id in new[] { ReleaseClient.Lite, ReleaseClient.Portable })
        {
            string root = Path.Combine(Path.GetTempPath(), "FluentSnap.QA." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string install = Path.Combine(root, id);
                System.IO.Compression.ZipFile.ExtractToDirectory(Path.Combine(previous, id + ".zip"), root);
                var old = Version.Parse(System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(install, "FluentSnap.exe"))
                    .ProductVersion!.Split('+')[0]);
                bool breakDelta = false;
                using var http = source == "github" ? ReleaseClient.CreateClient() : new HttpClient(new Handler(path =>
                {
                    var bytes = File.ReadAllBytes(Path.Combine(source, Path.GetFileName(path)));
                    if (breakDelta && path.Contains("-from-")) bytes[0] ^= 1;
                    return bytes;
                }));
                var client = new ReleaseClient(http);
                var release = await client.CheckAsync(id, default);
                Check(release.Increment(old) != null, "No applicable incremental package");
                async Task<string> Prepare(bool delta)
                {
                    string work = Path.Combine(install, ".fluentsnap-update-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(work);
                    bool used = await client.PrepareAsync(release, old, install, work, new Progress<DownloadProgress>(), default);
                    Check(used == delta, $"Unexpected package selection, delta={used}");
                    return Path.Combine(work, delta ? "delta" : "full");
                }

                string stage = await Prepare(true);
                if (source != "github")
                {
                    breakDelta = true;
                    string full = await Prepare(false);
                    Check(File.Exists(Path.Combine(full, "FluentSnap.exe")), "Missing full fallback");
                    Console.WriteLine($"PASS {id} tampered delta rejected and full archive verified");
                }

                string backup = Path.Combine(Path.GetDirectoryName(stage)!, "backup");
                PackageInstaller.Apply(release.Package, install, stage, backup, () => true);
                foreach (var entry in release.Package.Files)
                {
                    using var input = File.OpenRead(Path.Combine(install, entry.Name));
                    Check(Convert.ToHexString(SHA256.HashData(input)).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase),
                        "File differs after update: " + entry.Name);
                }
                Console.WriteLine($"PASS {id} {old} -> {release.Version}, {release.Package.Delta!.Size} bytes, {release.Package.Files.Length} files verified");
            }
            finally { Directory.Delete(root, true); }
        }
    }

    private sealed class Handler(Func<string, byte[]> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string url = request.RequestUri!.AbsoluteUri;
            string prefix = ReleaseClient.Releases + "/";
            Check(url.StartsWith(prefix, StringComparison.Ordinal), "Unexpected download origin");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(response(url[prefix.Length..])) });
        }
    }
}
