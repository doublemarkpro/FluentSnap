using FluentSnap.Capture;
using FluentSnap.Pinning;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using WinRT.Interop;
using Bitmap = System.Drawing.Bitmap;

namespace FluentSnap;

public sealed partial class MainWindow : Window
{
    private readonly nint _hwnd;
    private readonly WindowHost _host;
    private readonly TrayIcon _tray;
    private readonly TaskCompletionSource _firstLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private WindowLifetime _lifetime;
    private Controls.Editor? _editor;
    private CaptureMode _mode;
    private int _delay;
    private bool _busy, _closed, _modified, _exiting, _allowClose, _restoreWhenIdle;
    private uint _copiedSequence;
    private CancellationTokenSource? _countdown;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragBar);
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "FluentSnap.ico");
        _hwnd = WindowNative.GetWindowHandle(this);
        _host = new WindowHost(_hwnd, AppWindow, action => DispatcherQueue.TryEnqueue(() => OnHotkey(action)));
        _tray = new TrayIcon(_hwnd, icon, command => DispatcherQueue.TryEnqueue(() => OnTray(command)));
        _lifetime = WindowLifetime.Load(out var warning);
        _themeIcons = new ThemeIcons(_hwnd, AppWindow, TitleLogo, _tray);
        InitializeAppearance();
        CloseToTray.IsChecked = _lifetime.CloseToTray;
        if (warning != null) Report(warning);
        RefreshShortcuts();
        Welcome.SizeChanged += (_, e) => Hero.Height = Math.Clamp(e.NewSize.Height - 134, 36, 154);
        AppWindow.Closing += (_, e) =>
        {
            if (_allowClose) return;
            e.Cancel = true;
            if (_busy || _exiting) { _countdown?.Cancel(); return; }
            RequestClose(_lifetime.CloseToTray);
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _firstLoad.TrySetCanceled();
            DisposeAppearance();
            _tray.Dispose();
            _host.Dispose();
            PinManager.CloseAll();
            _editor?.Clear();
        };
    }

    internal async Task StartInTrayAsync()
    {
        // The HWND already receives tray messages and WM_HOTKEY without Activate().
        // Give temporary logon conflicts a few chances to clear, then leave the
        // warning visible in the main window until the user resolves them.
        if (!_host.HasUnavailable) return;
        foreach (int seconds in new[] { 2, 5, 10 })
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            if (_closed || _exiting || !_host.HasUnavailable) return;
            _host.RetryUnavailable();
            RefreshShortcuts();
        }
    }

    private void UpdateCaption()
    {
        var foreground = _accessibility.HighContrast ? AppTheme.ToUI(System.Drawing.SystemColors.WindowText) :
            Root.ActualTheme == ElementTheme.Dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        AppWindow.TitleBar.ButtonForegroundColor = foreground;
        AppWindow.TitleBar.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(140, foreground.R, foreground.G, foreground.B);
        UpdateModeIcons();
    }

    private void UpdateModeIcons()
    {
        var normal = Root.ActualTheme == ElementTheme.Dark ? System.Drawing.Color.WhiteSmoke : System.Drawing.Color.FromArgb(37, 47, 61);
        Microsoft.UI.Xaml.Media.ImageSource Glyph(CaptureMode mode) =>
            Controls.Editor.Icon(mode.ToString(), mode == _mode ? SelectedInk : normal, 18).Source;
        RegionIcon.Source = Glyph(CaptureMode.Region);
        WindowIcon.Source = Glyph(CaptureMode.Window);
        ScreenIcon.Source = Glyph(CaptureMode.FullScreen);
    }

    private void RefreshShortcuts()
    {
        Conflict.Message = _host.Warning ?? "";
        Conflict.IsOpen = _host.Warning != null;
        var region = _host.GetShortcut(HotkeyAction.Region);
        var selected = _host.GetShortcut(HotkeyAction.Capture);
        var pin = _host.GetShortcut(HotkeyAction.PinClipboard);
        _tray.SetHint(region);
        ToolTipService.SetToolTip(NewButton, selected.Length > 0 ? $"按当前模式截图  ·  {selected}" : "新建截图  ·  Ctrl + N");
        ToolTipService.SetToolTip(ClipboardPin, pin.Length > 0 ? $"从剪贴板贴图  ·  {pin}" : "从剪贴板贴图");
        var key = _mode == CaptureMode.Region && region.Length > 0 && _delay == 0 ? region : selected;
        if (key.Length == 0) key = "Ctrl + N";
        KeyHint.Children.Clear();
        void Hint(string text) => KeyHint.Children.Add(new TextBlock
        {
            Text = text, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75, FontSize = 13
        });
        Hint("按");
        foreach (var part in key.Split(" + "))
        {
            if (KeyHint.Children.Count > 1) Hint("+");
            KeyHint.Children.Add(new Border
            {
                Style = (Style)Root.Resources["KeyCap"],
                Child = new TextBlock { Text = part, FontSize = 13, TextAlignment = TextAlignment.Center }
            });
        }
        Hint("开始截图");
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        RegionButton.IsChecked = ReferenceEquals(sender, RegionButton);
        WindowButton.IsChecked = ReferenceEquals(sender, WindowButton);
        FullButton.IsChecked = ReferenceEquals(sender, FullButton);
        _mode = WindowButton.IsChecked == true ? CaptureMode.Window :
                FullButton.IsChecked == true ? CaptureMode.FullScreen : CaptureMode.Region;
        UpdateModeIcons();
        Headline.Text = _mode switch
        {
            CaptureMode.Window => "选择要截取的窗口",
            CaptureMode.FullScreen => "截取所有显示器的画面",
            _ => "框选后双击复制，按空格贴图"
        };
        RefreshShortcuts();
    }

    private void Delay_Click(object sender, RoutedEventArgs e)
    {
        var item = (RadioMenuFlyoutItem)sender;
        _delay = int.Parse((string)item.Tag);
        DelayText.Text = item.Text;
        RefreshShortcuts();
    }

    private void OnHotkey(HotkeyAction action)
    {
        if (_closed || _exiting) return;
        switch (action)
        {
            case HotkeyAction.Region: RequestCapture(quick: true); break;
            case HotkeyAction.Capture: RequestCapture(); break;
            case HotkeyAction.PinClipboard: Run(PinClipboardAsync); break;
            case HotkeyAction.TogglePins: TogglePins(); break;
        }
    }

    private void OnTray(TrayCommand command)
    {
        if (_closed || _exiting) return;
        switch (command)
        {
            case TrayCommand.Show: Restore(); break;
            case TrayCommand.Capture: RequestCapture(quick: true); break;
            case TrayCommand.PinClipboard: Run(PinClipboardAsync); break;
            case TrayCommand.TogglePins: TogglePins(); break;
            case TrayCommand.Shortcuts: Run(ShowSettingsAsync); break;
            case TrayCommand.CheckUpdates: Run(CheckForUpdatesAsync); break;
            case TrayCommand.Quit: RequestClose(keepRunning: false); break;
            case TrayCommand.Unavailable: EnsureReachable(); break;
        }
    }

    private void New_Click(object sender, RoutedEventArgs e) => RequestCapture();
    private void RequestCapture(bool quick = false)
    {
        if (_countdown != null) _countdown.Cancel();
        else Run(() => CaptureAsync(quick ? CaptureMode.Region : _mode, quick ? 0 : _delay));
    }

    private void Report(string message, string? dimensions = null)
    {
        if (_closed) return;
        dimensions ??= _editor is { HasImage: true } ? _editor.Dimensions : null;
        Status.Text = dimensions == null ? message : $"{dimensions}    ·    {message}";
        ToolTipService.SetToolTip(Status, message);
    }

    private async void Run(Func<Task> action)
    {
        if (_busy || _closed || _exiting) return;
        _busy = true;
        Root.IsHitTestVisible = false;
        try
        {
            _editor?.CommitText();
            await action();
        }
        catch (OperationCanceledException) { Report("已取消"); }
        catch (Exception ex)
        {
            BringForward();
            Report($"操作失败，{ex.Message}");
        }
        finally
        {
            _busy = false;
            if (!_closed && !_exiting)
            {
                Root.IsHitTestVisible = true;
                if (_restoreWhenIdle)
                {
                    _restoreWhenIdle = false;
                    BringForward();
                }
                // A shell restart during a capture must not leave a hidden, unreachable app.
                EnsureReachable();
            }
        }
    }

    internal void Restore()
    {
        if (_closed || _exiting) return;
        // A manual launch during a capture must not place our window in the screenshot.
        if (_busy && !AppWindow.IsVisible) _restoreWhenIdle = true;
        else BringForward();
    }

    private void BringForward()
    {
        if (!AppWindow.IsVisible) AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
            presenter.Restore();
        Activate();
    }

    private async Task BringForwardAsync()
    {
        BringForward();
        // A cold tray launch has a native HWND but its XAML tree is not ready
        // for dialogs or editor layout until the first Loaded event.
        await _firstLoad.Task;
    }

    private void RequestClose(bool keepRunning)
    {
        switch (WindowLifetime.OnClose(keepRunning, keepRunning && _tray.EnsureReady()))
        {
            case CloseAction.HideToTray: AppWindow.Hide(); break;
            case CloseAction.Minimize: MinimizeToTaskbar(); break;
            case CloseAction.RequestQuit: Run(QuitAsync); break;
        }
    }

    private void MinimizeToTaskbar()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.Minimize(false);
        if (!AppWindow.IsVisible) AppWindow.Show(false);
        Report("通知区域暂不可用，已保留窗口和全局快捷键");
    }

    private void EnsureReachable()
    {
        if (!_tray.Retrying && WindowLifetime.NeedsTaskbarFallback(_tray.Ready, AppWindow.IsVisible, _busy))
            MinimizeToTaskbar();
    }

    private void MoreMenu_Opening(object sender, object args) =>
        StartWithWindows.IsChecked = StartupRegistration.IsEnabled();

    private void StartWithWindows_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = StartWithWindows.IsChecked;
        try
        {
            StartupRegistration.SetEnabled(enabled);
            Report(enabled ? "登录 Windows 后将静默启动到托盘，不打开主窗口" : "已关闭开机自启动");
        }
        catch (InvalidOperationException ex)
        {
            StartWithWindows.IsChecked = StartupRegistration.IsEnabled();
            Report(ex.Message);
        }
    }

    private void CloseToTray_Click(object sender, RoutedEventArgs e)
    {
        var updated = _lifetime with { CloseToTray = CloseToTray.IsChecked };
        if (!updated.TrySave())
        {
            CloseToTray.IsChecked = _lifetime.CloseToTray;
            Report("无法保存关闭设置，已保留原来的选择");
            return;
        }
        _lifetime = updated;
        Report(_lifetime.CloseToTray ? "关闭窗口后仍可使用全局快捷键" : "关闭窗口时将退出 FluentSnap");
    }

    private async Task<bool> CanReplaceAsync(bool closing = false)
    {
        if (!WindowLifetime.NeedsExport(_modified, _copiedSequence, ImageTransfer.ClipboardSequence)) return true;
        await BringForwardAsync();
        var prompt = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = AppTheme.Mode,
            Title = "保留当前标注？",
            Content = closing ? "关闭后，未导出的标注将丢失。" : "继续后，新的图片将替换当前图片。",
            PrimaryButtonText = closing ? "保存并关闭" : "另存为并继续",
            SecondaryButtonText = closing ? "放弃标注" : "直接继续",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };
        return (await prompt.ShowAsync()) switch
        {
            ContentDialogResult.Primary => await SaveAsync(),
            ContentDialogResult.Secondary => true,
            _ => false
        };
    }

    private async Task CaptureAsync(CaptureMode mode, int delay)
    {
        bool visible = AppWindow.IsVisible;
        bool minimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        if (visible && !minimized) AppWindow.Hide();
        CaptureResult? result;
        try
        {
            using var timer = new CancellationTokenSource();
            _countdown = timer;
            try { await Task.Delay((visible && !minimized ? 165 : 30) + 1000 * delay, timer.Token); }
            finally { _countdown = null; }
            result = await DesktopCapture.CaptureAsync(mode);
        }
        finally
        {
            // Return focus to the chat or document behind the overlay. Only the editor needs activation.
            if (visible && !minimized && !_closed) AppWindow.Show(false);
        }
        if (result == null) { Report("已取消截图"); return; }

        var image = result.Image;
        bool transferred = false;
        try
        {
            if (result.Action == CaptureAction.Ocr)
            {
                var command = await ExtractAsync(image, true);
                if (command != ContentDialogResult.Secondary)
                {
                    if (!visible) RequestClose(keepRunning: true);
                    else if (minimized && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Minimize();
                    return;
                }
            }
            if (result.Action == CaptureAction.Pin)
            {
                transferred = true;
                PinManager.Show(image, result.ScreenBounds);
                Report("已贴到桌面");
                return;
            }
            if (result.Action == CaptureAction.Copy)
            {
                try
                {
                    await ImageTransfer.CopyAsync(image);
                    _copiedSequence = 0;
                    Report("选区已复制到剪贴板", $"{image.Width} × {image.Height} px");
                    return;
                }
                catch
                {
                    if (!await CanReplaceAsync()) return;
                    await BringForwardAsync();
                    transferred = true;
                    Present(image, cornerRadius: result.CornerRadius);
                    Report("剪贴板暂不可用，可重新复制或另存为");
                    return;
                }
            }
            if (result.Action == CaptureAction.Save)
            {
                await BringForwardAsync();
                var file = await ImageTransfer.PickSaveFileAsync(_hwnd);
                if (file != null)
                {
                    await ImageTransfer.SaveAsync(file, image);
                    Report($"已保存到 {file.Path}");
                    return;
                }
                // Keep the annotated result available if the save picker is cancelled.
            }
            if (AutoCopy.IsChecked) _copiedSequence = 0;
            if (!await CanReplaceAsync()) return;
            await BringForwardAsync();
            transferred = true;
            Present(image, result.Marks, result.CornerRadius);
            if (AutoCopy.IsChecked && result.Action == CaptureAction.Edit) await CopyAsync();
        }
        finally { if (!transferred) image.Dispose(); }
    }

    private void Present(Bitmap image, Editing.Mark[]? marks = null, int cornerRadius = 0)
    {
        if (_editor == null)
        {
            var editor = _editor = new Controls.Editor();
            editor.Changed += () =>
            {
                _modified = editor.HasMarks;
                _copiedSequence = 0;
                Report(_modified ? "已修改" : "已恢复原图");
            };
            editor.DismissRequested += () => Run(DismissAsync);
            editor.CopyRequested += () => Run(CopyAsync);
            editor.OcrRequested += () => Run(ExtractCurrentAsync);
            EditorSlot.Content = editor;
        }
        EditorSlot.Visibility = Visibility.Visible;
        _editor.LoadImage(image, marks, cornerRadius);
        _modified = _editor.HasMarks;
        _copiedSequence = 0;
        Welcome.Visibility = HideButton.Visibility = Visibility.Collapsed;
        ExportBar.Visibility = Visibility.Visible;
        Report(_editor.IsTall ? "滚动查看  ·  Ctrl + T 提取文字" : "双击复制  ·  Ctrl + P 贴图");
    }

    private async Task<ContentDialogResult> ExtractAsync(Bitmap image, bool offerEditor)
    {
        await BringForwardAsync();
        var dialog = new Controls.OcrDialog(image, offerEditor) { XamlRoot = Root.XamlRoot, RequestedTheme = AppTheme.Mode };
        var result = await dialog.ReadAsync();
        if (result == ContentDialogResult.Primary)
        {
            _copiedSequence = 0;
            Report("文字已复制到剪贴板", $"{image.Width} × {image.Height} px");
        }
        return result;
    }

    private async Task ExtractCurrentAsync()
    {
        if (_editor is not { HasImage: true }) return;
        using var image = _editor.Export();
        await ExtractAsync(image, false);
    }

    private async Task DismissAsync()
    {
        if (!await CanReplaceAsync(closing: true)) return;
        _editor?.Clear();
        EditorSlot.Content = null;
        _editor = null;
        _modified = false;
        _copiedSequence = 0;
        EditorSlot.Visibility = ExportBar.Visibility = Visibility.Collapsed;
        Welcome.Visibility = HideButton.Visibility = Visibility.Visible;
        Report("");
    }

    private void Open_Click(object sender, RoutedEventArgs e) => Run(OpenAsync);
    private async Task OpenAsync()
    {
        if (!await CanReplaceAsync()) return;
        await BringForwardAsync();
        var image = await ImageTransfer.OpenAsync(_hwnd);
        if (image != null) Present(image);
    }

    private void Copy_Click(object sender, RoutedEventArgs e) => Run(CopyAsync);
    private async Task CopyAsync()
    {
        if (_editor is not { HasImage: true }) return;
        using var bitmap = _editor.Export();
        await ImageTransfer.CopyAsync(bitmap);
        _copiedSequence = ImageTransfer.ClipboardSequence;
        Report("已复制到剪贴板");
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Run(SaveAsync);
    private async Task<bool> SaveAsync()
    {
        if (_editor is not { HasImage: true }) return false;
        await BringForwardAsync();
        var file = await ImageTransfer.PickSaveFileAsync(_hwnd);
        if (file == null || _closed) return false;
        using var bitmap = _editor.Export();
        await ImageTransfer.SaveAsync(file, bitmap);
        _modified = false;
        Report($"已保存到 {file.Path}");
        return true;
    }

    private void Pin_Click(object sender, RoutedEventArgs e) => PinCurrent();
    private void PinCurrent()
    {
        if (_busy || _editor is not { HasImage: true }) return;
        PinManager.Show(_editor.Export());
        Report("已贴图，右键可调整大小和透明度");
    }

    private void ClipboardPin_Click(object sender, RoutedEventArgs e) => Run(PinClipboardAsync);
    private async Task PinClipboardAsync()
    {
        var image = await ImageTransfer.ReadClipboardAsync();
        if (image == null)
        {
            BringForward();
            Report("剪贴板里没有图片，请先复制一张图片");
            return;
        }
        PinManager.Show(image);
        Report("已从剪贴板贴图");
    }

    private void Toggle_Click(object sender, RoutedEventArgs e) => TogglePins();
    private void TogglePins()
    {
        if (PinManager.Count == 0) { Report("当前没有贴图"); return; }
        PinManager.ToggleVisibility();
    }

    private void ClosePins_Click(object sender, RoutedEventArgs e) => Run(async () =>
    {
        if (PinManager.Count == 0) { Report("当前没有贴图"); return; }
        var prompt = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = AppTheme.Mode, Title = $"关闭所有 {PinManager.Count} 张贴图？",
            Content = "未保存的贴图将无法恢复。", PrimaryButtonText = "关闭贴图", CloseButtonText = "取消"
        };
        if (await prompt.ShowAsync() == ContentDialogResult.Primary) PinManager.CloseAll();
    });

    private void Tray_Click(object sender, RoutedEventArgs e) => RequestClose(keepRunning: true);
    private void CheckForUpdates_Click(object sender, RoutedEventArgs e) => Run(CheckForUpdatesAsync);
    private void Quit_Click(object sender, RoutedEventArgs e) => RequestClose(keepRunning: false);

    // The updater can ask for consent before launching its helper. Nothing closes
    // until the normal exit path or CloseForUpdate explicitly commits the exit.
    private async Task<bool> CanQuitAsync()
    {
        _editor?.CommitText();
        if (!await CanReplaceAsync(closing: true)) return false;
        int count = PinManager.Count;
        if (count == 0) return true;
        await BringForwardAsync();
        var prompt = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, RequestedTheme = AppTheme.Mode, Title = "退出 FluentSnap？",
            Content = $"退出会关闭 {count} 张贴图，未保存的贴图将无法恢复。",
            PrimaryButtonText = "退出", CloseButtonText = "取消"
        };
        return await prompt.ShowAsync() == ContentDialogResult.Primary;
    }

    private async Task QuitAsync()
    {
        if (await CanQuitAsync()) await FinishExitAsync();
    }

    private void CloseForUpdate() => _ = FinishExitAsync();

    private async Task FinishExitAsync()
    {
        if (_closed || _exiting) return;
        _exiting = true;
        Root.IsHitTestVisible = false;
        try
        {
            // A pin may still have an in-flight save on its own STA.
            await PinManager.CloseAllAsync();
            _allowClose = true;
            if (!DispatcherQueue.TryEnqueue(Close)) Close();
        }
        catch (Exception ex)
        {
            _allowClose = _exiting = false;
            if (_closed) return;
            Root.IsHitTestVisible = true;
            BringForward();
            Report($"无法退出，{ex.Message}");
        }
    }

    private void Hotkeys_Click(object sender, RoutedEventArgs e) => Run(ShowSettingsAsync);
    private async Task ShowSettingsAsync()
    {
        await BringForwardAsync();
        await _host.ShowSettingsAsync(Root.XamlRoot);
        RefreshShortcuts();
    }

    private void Shortcut(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_busy || _exiting || _editor?.Typing == true) return;
        args.Handled = true;
        switch (sender.Key)
        {
            case VirtualKey.N: RequestCapture(); break;
            case VirtualKey.O: Run(OpenAsync); break;
            case VirtualKey.C: Run(CopyAsync); break;
            case VirtualKey.S: Run(SaveAsync); break;
            case VirtualKey.P: PinCurrent(); break;
            case VirtualKey.T: Run(ExtractCurrentAsync); break;
            case VirtualKey.Z: _editor?.Undo(); break;
            case VirtualKey.Y: _editor?.Redo(); break;
            default: args.Handled = false; break;
        }
    }
}
