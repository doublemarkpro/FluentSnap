using System.Net.Http;
using FluentSnap.Updates;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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
        string? work = null;
        try
        {
            string install = UpdateProcess.Root;
            string edition = ReleaseClient.Edition(install);
            bool installed = UpdateProcess.IsInstalled();
            string label = edition == ReleaseClient.Lite
                ? (installed ? "轻量安装版" : "轻量版")
                : (installed ? "离线安装版" : "便携版");
            Version current = ReleaseClient.Current;
            using var http = ReleaseClient.CreateClient();
            var client = new ReleaseClient(http);
            var release = await ProgressDialogAsync("检查更新", $"正在连接 GitHub   ·   {label} v{current}",
                (progress, token) => client.CheckAsync(edition, token));
            if (release.Version <= current)
            {
                await UpdateMessageAsync("已是最新版本", $"FluentSnap {label} v{current}\n当前没有可用的稳定版更新。");
                return;
            }

            var delta = release.Increment(current);
            var asset = delta ?? release.Package.Full;
            string size = asset.Size < 1048576 ? $"{asset.Size / 1024d:0.#} KiB" : $"{asset.Size / 1048576d:0.0} MiB";
            string details = delta != null
                ? $"优先下载增量包 {size}。若本地文件不匹配，将改用 {release.Package.Full.Size / 1048576d:0.0} MiB 的完整包。"
                : $"将下载 {size} 的完整包。";
            var confirm = new ContentDialog
            {
                XamlRoot = Root.XamlRoot,
                Title = $"发现新版本 v{release.Version}",
                Content = $"{label}   ·   v{current} → v{release.Version}\n\n{details}\n校验通过后将自动重启，保留快捷键和托盘设置。",
                PrimaryButtonText = "下载并重启",
                CloseButtonText = "稍后"
            };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary || !await CanQuitAsync()) return;
            work = UpdateProcess.CreateWorkspace();
            bool incremental = await ProgressDialogAsync("正在更新 FluentSnap", "正在准备下载…",
                (progress, token) => client.PrepareAsync(release, current, install, work, progress, token));
            Report("更新已验证，准备重启…");
            await UpdateProcess.StartInstallerAsync(work, incremental);
            work = null; // The replacement process cleans up after it has reached Loaded.
            CloseForUpdate();
        }
        catch (OperationCanceledException e) when (e is not TaskCanceledException) { Report("已取消更新"); }
        catch (Exception e)
        {
            string message = e switch
            {
                HttpRequestException or TaskCanceledException => "暂时无法从 GitHub 获取更新。请检查网络连接，稍后再试。",
                UnauthorizedAccessException => "当前程序目录不可写。请将完整的程序文件夹移至可写位置后再试。",
                InvalidDataException or InvalidOperationException => e.Message,
                _ => "无法完成下载或校验。请检查可用磁盘空间，或从 GitHub 下载完整包。"
            };
            await UpdateMessageAsync("未能更新", message + "\n当前安装未更改。");
        }
        finally { if (work != null) UpdateProcess.Cleanup(work); }
    }

    private async Task UpdateMessageAsync(string title, string message)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new HyperlinkButton
        {
            Content = "查看 GitHub 发布记录", NavigateUri = new Uri(ReleaseClient.Releases)
        });
        await new ContentDialog { XamlRoot = Root.XamlRoot, Title = title, Content = panel, CloseButtonText = "关闭" }.ShowAsync();
    }

    private async Task<T> ProgressDialogAsync<T>(string title, string initial,
        Func<IProgress<DownloadProgress>, CancellationToken, Task<T>> run)
    {
        using var cancel = new CancellationTokenSource();
        var text = new TextBlock { Text = initial, TextWrapping = TextWrapping.Wrap };
        var bar = new ProgressBar { IsIndeterminate = true, Minimum = 0, Maximum = 100 };
        var stack = new StackPanel { Width = 330, Spacing = 16, Children = { text, bar } };
        var dialog = new ContentDialog { XamlRoot = Root.XamlRoot, Title = title, Content = stack, CloseButtonText = "取消" };
        var progress = new Progress<DownloadProgress>(p =>
        {
            text.Text = p.Message;
            bar.IsIndeterminate = false;
            bar.Value = p.Percent;
        });
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Opened += (_, _) => opened.TrySetResult();
        bool finished = false;
        dialog.Closing += (_, _) =>
        {
            if (finished) return;
            cancel.Cancel();
            opened.TrySetResult();
        };
        var display = dialog.ShowAsync().AsTask();
        try
        {
            if (await Task.WhenAny(opened.Task, display) == display) await display;
            var result = await run(progress, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancel.Token);
        }
        finally
        {
            finished = true;
            if (!cancel.IsCancellationRequested) dialog.Hide();
            await display;
        }
    }
}
