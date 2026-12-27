using FluentSnap.Controls;
using FluentSnap.Updates;
using Microsoft.UI.Xaml;

namespace FluentSnap;

public sealed partial class MainWindow
{
    internal void OnUpdateLaunch(string[] command)
    {
        if (command.Length != 4) return;
        void Loaded(object sender, RoutedEventArgs args)
        {
            Root.Loaded -= Loaded;
            if (UpdateProcess.Complete(command) is { } message) Report(message);
        }
        Root.Loaded += Loaded;
    }

    private async Task CheckForUpdatesAsync()
    {
        await BringForwardAsync();
        string install = UpdateProcess.Root;
        string edition = ReleaseClient.Edition(install);
        bool installed = UpdateProcess.IsInstalled();
        string label = edition == ReleaseClient.Lite
            ? (installed ? "轻量安装版" : "轻量版")
            : (installed ? "离线安装版" : "便携版");
        Version current = ReleaseClient.Current;
        using var http = ReleaseClient.CreateClient();
        var client = new ReleaseClient(http);
        while (true)
        {
            var check = new UpdateDialog(Root.XamlRoot, label, current);
            SignedRelease? release = null;
            var choice = await check.RunAsync(async token =>
            {
                release = await client.CheckAsync(edition, token);
                token.ThrowIfCancellationRequested();
                check.ShowRelease(release);
            });
            if (choice == UpdateChoice.Retry) continue;
            // Close the modal before any unsaved-image or pin confirmation.
            if (choice != UpdateChoice.Install || release == null || !await CanQuitAsync()) return;

            var transfer = new UpdateDialog(Root.XamlRoot, label, current);
            var delta = release.Increment(current);
            transfer.ShowProgress(release, new(UpdatePhase.Download, delta != null, 0,
                (delta ?? release.Package.Full).Size));
            string? work = null;
            try
            {
                choice = await transfer.RunAsync(async token =>
                {
                    work = UpdateProcess.CreateWorkspace();
                    var progress = new Progress<DownloadProgress>(p => transfer.ShowProgress(release, p));
                    bool incremental = await client.PrepareAsync(release, current, install, work, progress, token);
                    token.ThrowIfCancellationRequested();
                    transfer.Starting();
                    await UpdateProcess.StartInstallerAsync(work, incremental);
                    work = null; // The verified helper owns the workspace from here.
                    transfer.Complete();
                });
            }
            finally { if (work != null) UpdateProcess.Cleanup(work); }
            if (choice == UpdateChoice.Retry) continue;
            if (choice == UpdateChoice.Restarting) CloseForUpdate();
            else Report("已取消更新");
            return;
        }
    }
}
