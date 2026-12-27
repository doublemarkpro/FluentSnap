// C# 5 / .NET Framework 4.8. The WinUI app and its redistributables may not exist yet.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("FluentSnap 安装程序")]
[assembly: AssemblyProduct("FluentSnap")]
[assembly: AssemblyCompany("doublemarkpro")]

internal sealed class SetupEngine : IDisposable
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            using (var engine = new SetupEngine())
            {
                // Preserve Inno's command-line syntax (including quoted /DIR and /LOG)
                // and the original working directory for unattended deployments.
                if (args.Length != 0) return engine.Forward();
                return new Wizard(engine).Show();
            }
        }
        catch (Exception ex)
        {
            if (args.Length == 0)
                MessageBox.Show("无法打开安装向导。\n" + ex.GetBaseException().Message,
                    "FluentSnap", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    // One private working directory per wizard. A stale probe must never race
    // another probe or the real install for wizard.state or Inno's SetupMutex.
    readonly object gate = new object();
    readonly string folder, worker, stateFile, cancelFile;
    bool disposed;

    internal SetupEngine()
    {
        folder = Path.Combine(Path.GetTempPath(), "FluentSnap.Setup." + Guid.NewGuid().ToString("N"));
        worker = Path.Combine(folder, "Setup.exe");
        stateFile = Path.Combine(folder, "wizard.state");
        cancelFile = Path.Combine(folder, "wizard.cancel");
        Directory.CreateDirectory(folder);
        try
        {
            using (var data = Assembly.GetExecutingAssembly().GetManifestResourceStream("Setup.exe"))
            using (var output = new FileStream(worker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                data.CopyTo(output);
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            try
            {
                File.Delete(stateFile);
                File.Delete(stateFile + ".tmp");
                File.Delete(cancelFile);
                File.Delete(worker);
                Directory.Delete(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    ProcessStartInfo StartInfo(string arguments)
    {
        var start = new ProcessStartInfo(worker, arguments) { UseShellExecute = false };
        start.EnvironmentVariables.Remove("FLUENTSNAP_WIZARD");
        start.EnvironmentVariables.Remove("FLUENTSNAP_APPROVED");
        return start;
    }

    int Forward()
    {
        string command = Environment.CommandLine;
        bool quoted = false;
        int index = 0;
        for (; index < command.Length; index++)
        {
            if (command[index] == '"') quoted = !quoted;
            if (!quoted && (command[index] == ' ' || command[index] == '\t')) break;
        }
        using (var child = Process.Start(StartInfo(command.Substring(index).TrimStart())))
        {
            child.WaitForExit();
            return child.ExitCode;
        }
    }

    internal static bool Running()
    {
        Mutex running;
        if (!Mutex.TryOpenExisting(@"Local\FluentSnap.4ADFF253.Running", out running)) return false;
        running.Dispose();
        return true;
    }

    internal int Probe(string path)
    {
        return Run(path, -1, "", null);
    }

    internal void Install(string path, int approved, bool shortcut, bool startup, IProgress<string> progress)
    {
        if (Running()) throw new InvalidOperationException(RunningHint);
        string tasks = (shortcut ? "desktopicon" : "!desktopicon") + "," + (startup ? "startup" : "!startup");
        Run(path, approved, " /TASKS=\"" + tasks + "\"", progress);
    }

    const string RunningHint = "请先保存截图和贴图，右键单击系统托盘中的 FluentSnap 图标，选择「退出 FluentSnap」后重试。";

    internal void CancelDownload()
    {
        File.WriteAllText(cancelFile, "");
    }

    string ReadState()
    {
        try
        {
            using (var file = new FileStream(stateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(file))
                return reader.ReadToEnd().Trim();
        }
        catch (IOException) { return ""; } // The child may be replacing the previous frame.
    }

    int Run(string path, int approved, string options, IProgress<string> progress)
    {
        lock (gate)
        {
            if (disposed) throw new ObjectDisposedException("Setup");
            File.Delete(stateFile);
            File.Delete(cancelFile);
            bool probe = approved < 0;
            var start = StartInfo("/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=\"" + path + "\"" + options);
            start.WorkingDirectory = folder;
            start.CreateNoWindow = true;
            start.EnvironmentVariables["FLUENTSNAP_WIZARD"] = probe ? "probe" : "install";
            start.EnvironmentVariables["FLUENTSNAP_APPROVED"] = approved.ToString();
            using (var child = Process.Start(start))
            {
                string last = "";
                while (!child.WaitForExit(100))
                {
                    if (progress == null) continue;
                    string frame = ReadState();
                    if (frame.Length != 0 && frame != last) progress.Report(last = frame);
                }
                string result = ReadState();
                if (result.StartsWith("error|")) throw new InvalidOperationException(result.Substring(6));
                if (result == "cancel") throw new OperationCanceledException();
                if (probe)
                {
                    // InitializeSetup returns False to finish the read-only probe.
                    int mask;
                    if (child.ExitCode == 1 && result.StartsWith("ready|") &&
                        int.TryParse(result.Substring(6), out mask) && mask >= 0 && mask <= 7) return mask;
                }
                else if (child.ExitCode == 0) return 0;
                if (Running()) throw new InvalidOperationException(RunningHint);
                throw new IOException("请检查安装目录的写入权限，并确认没有其他安装程序在运行。错误码 " + child.ExitCode + "。");
            }
        }
    }
}
