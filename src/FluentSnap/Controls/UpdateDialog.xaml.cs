using System.Net.Http;
using FluentSnap.Updates;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Color = System.Drawing.Color;

namespace FluentSnap.Controls;

internal enum UpdateChoice { Dismiss, Install, Retry, Restarting }

public sealed partial class UpdateDialog : ContentDialog
{
    private readonly Version _current;
    private UpdateChoice _action, _result;
    private (UpdatePhase Phase, bool Incremental)? _lastPhase;
    private bool _starting, _closed;

    internal UpdateDialog(XamlRoot root, string edition, Version current)
    {
        InitializeComponent();
        XamlRoot = root;
        RequestedTheme = AppTheme.Mode;
        if (AppTheme.ArtColor is uint rgb) ApplyPalette(rgb);
        _current = current;
        Edition.Text = edition;
        Notes.NavigateUri = new Uri(ReleaseClient.Releases + "/latest");
        Card.Width = Math.Min(468, Math.Max(300, root.Size.Width - 52));
        if (Card.Width < 425) Art.Visibility = Visibility.Collapsed;
        Checking();
    }

    private void ApplyPalette(uint rgb)
    {
        // Keep high-contrast colors and semantic success/warning indicators intact.
        foreach (bool dark in new[] { false, true })
        {
            var palette = (ResourceDictionary)Resources.ThemeDictionaries[dark ? "Default" : "Light"];
            SolidColorBrush Solid(string key) => (SolidColorBrush)palette[key];
            foreach (string key in new[] { "Surface", "Footer", "TextStrong", "TextQuiet", "Line", "ActionFill", "AccentWave" })
            {
                var brush = Solid(key);
                brush.Color = ArtPalette.Tint(brush.Color, rgb);
            }
            foreach (string key in new[] { "Sky", "Fade" })
                foreach (var stop in ((LinearGradientBrush)palette[key]).GradientStops)
                    stop.Color = ArtPalette.Tint(stop.Color, rgb);

            var accent = AppTheme.Accent(dark);
            var toward = dark ? Color.White : Color.Black;
            Solid("ActionInk").Color = AppTheme.ToUI(ThemePalette.Mix(accent, toward, .08));
            Solid("PrimaryFill").Color = AppTheme.ToUI(accent);
            Solid("AccentButtonBackgroundPointerOver").Color = AppTheme.ToUI(ThemePalette.Mix(accent, toward, .13));
            Solid("AccentButtonBackgroundPressed").Color = AppTheme.ToUI(ThemePalette.Mix(accent, toward, .22));
            foreach (string key in new[] { "PrimaryText", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" })
                Solid(key).Color = AppTheme.ToUI(AppTheme.OnAccent(dark));
        }
    }

    private static string Size(long bytes) => bytes < 1048576
        ? $"{bytes / 1024d:0.#} KiB" : $"{bytes / 1048576d:0.0} MiB";

    private void Status(FrameworkElement icon, string headline, string detail)
    {
        BusyRing.IsActive = icon == BusyRing;
        foreach (var element in new FrameworkElement[] { BusyRing, Success, Download, Warning })
            element.Visibility = element == icon ? Visibility.Visible : Visibility.Collapsed;
        Headline.Text = headline;
        Detail.Text = detail;
        AutomationProperties.SetName(this, $"FluentSnap · {headline}");
    }

    private void Actions(string? dismiss, string? primary = null, UpdateChoice action = UpdateChoice.Dismiss)
    {
        _action = action;
        Action.Content = primary;
        Action.Visibility = primary == null ? Visibility.Collapsed : Visibility.Visible;
        if (dismiss == null && primary != null && Dismiss.FocusState != FocusState.Unfocused)
            Action.Focus(Dismiss.FocusState);
        Dismiss.Content = dismiss;
        Dismiss.Visibility = dismiss == null ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(Dismiss, primary == null ? 2 : 1);
    }

    private void Checking()
    {
        Status(BusyRing, "正在检查更新", $"当前版本 v{_current}   ·   正在连接 GitHub");
        Actions("取消");
    }

    internal void ShowRelease(SignedRelease release)
    {
        if (release.Version <= _current)
        {
            Status(Success, "已是最新版本", $"v{_current}   ·   上次检查 {DateTime.Now:HH:mm}");
            Actions(null, "完成");
        }
        else
        {
            var delta = release.Increment(_current);
            var full = release.Package.Full;
            Status(Download, "发现新版本", $"v{_current}    →    v{release.Version}");
            Package.Text = delta == null ? $"完整包  {Size(full.Size)}" : $"增量包  {Size(delta.Size)}";
            Badge.Visibility = Visibility.Visible;
            Explanation.Text = (delta == null ? "" : $"若增量包不适用，将下载 {Size(full.Size)} 的完整包。\n")
                + "更新后自动重启 FluentSnap，保留快捷键和托盘设置。";
            Explanation.Visibility = Visibility.Visible;
            Actions("稍后", "下载并重启", UpdateChoice.Install);
        }
    }

    internal void ShowProgress(SignedRelease release, DownloadProgress update)
    {
        if (_closed || _starting || _action == UpdateChoice.Retry) return;
        bool verify = update.Phase == UpdatePhase.Verify;
        if (_lastPhase != (update.Phase, update.Incremental))
        {
            _lastPhase = (update.Phase, update.Incremental);
            var kind = update.Incremental ? "增量包" : "完整包";
            var fallback = !update.Incremental && release.Increment(_current) != null;
            Status(verify ? BusyRing : Download, verify ? "正在校验文件" : $"正在下载{kind}", verify
                ? $"正在验证 v{release.Version} 的{kind}并准备安装"
                : fallback ? "增量更新未完成，已切换到完整包" : $"FluentSnap  v{release.Version}");
            Transfer.Visibility = verify ? Visibility.Collapsed : Visibility.Visible;
            Actions("取消更新");
        }
        if (verify) return;
        Meter.Value = update.Percent;
        Amount.Text = update.Total < 1048576
            ? $"{update.Received / 1024d:0.#} / {Size(update.Total)}"
            : $"{update.Received / 1048576d:0.0} / {Size(update.Total)}";
        Percent.Text = $"{(int)update.Percent}%";
    }

    internal void Starting()
    {
        _starting = true;
        Status(BusyRing, "正在准备重启", "文件校验通过，正在启动更新程序");
        Transfer.Visibility = Visibility.Collapsed;
        Actions(null);
    }

    internal void Complete()
    {
        _result = UpdateChoice.Restarting;
        Hide();
    }

    internal void ShowFailure(Exception error)
    {
        _starting = false;
        var message = error switch
        {
            HttpRequestException or OperationCanceledException => "暂时无法连接 GitHub，请检查网络后重试。",
            UnauthorizedAccessException => "当前目录不可写，请检查权限或使用安装程序更新。",
            InvalidDataException or InvalidOperationException => error.Message,
            _ => "请检查可用磁盘空间，或从 GitHub 下载完整安装包。"
        };
        Status(Warning, "更新未完成", message);
        Transfer.Visibility = Badge.Visibility = Visibility.Collapsed;
        Explanation.Text = $"当前版本 v{_current} 未更改。";
        Explanation.Visibility = Visibility.Visible;
        Actions("关闭", "重新检查", UpdateChoice.Retry);
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        _result = _action;
        Hide();
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Hide();

    // Keep one native modal open from the initial check to its result. On
    // cancellation wait for the worker to stop before releasing HTTP or files.
    internal async Task<UpdateChoice> RunAsync(Func<CancellationToken, Task> operation)
    {
        using var stop = new CancellationTokenSource();
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Opened += (_, _) =>
        {
            Dismiss.Focus(FocusState.Pointer);
            opened.TrySetResult();
        };
        Closing += (_, args) =>
        {
            if (_starting && _result != UpdateChoice.Restarting) { args.Cancel = true; return; }
            _closed = true;
            stop.Cancel();
        };
        var display = ShowAsync().AsTask();
        if (await Task.WhenAny(opened.Task, display) != display && !_closed)
        {
            try { await operation(stop.Token); }
            catch (Exception ex)
            {
                if (!_closed) ShowFailure(ex);
            }
        }
        await display;
        return _result;
    }
}
