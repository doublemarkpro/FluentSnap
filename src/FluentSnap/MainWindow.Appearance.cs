using FluentSnap.Controls;
using FluentSnap.Pinning;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.ViewManagement;
using Color = System.Drawing.Color;

namespace FluentSnap;

public sealed partial class MainWindow
{
    private readonly ThemeIcons _themeIcons;
    private readonly ShortcutIconSync _shortcutIcons = new();
    private readonly UISettings _systemColors = new();
    private readonly AccessibilitySettings _accessibility = new();
    private AppearanceDialog? _appearanceDialog;
    private double _scale;

    private Color SelectedInk => _accessibility.HighContrast ? System.Drawing.SystemColors.HighlightText :
        AppTheme.OnAccent(Root.ActualTheme == ElementTheme.Dark);

    private uint SystemRgb
    {
        get
        {
            var color = _systemColors.GetColorValue(UIColorType.Accent);
            return (uint)(color.R << 16 | color.G << 8 | color.B);
        }
    }

    private void InitializeAppearance()
    {
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        // UISettings also reports palette changes on contrast-theme transitions.
        // HighContrastChanged requires a CoreWindow and fails on a desktop HWND.
        _systemColors.ColorValuesChanged += SystemColorsChanged;
        _shortcutIcons.Failed += ShortcutIconFailed;
        AppWindow.Changed += WindowChanged;
        CaptureBar.SizeChanged += (_, args) =>
        {
            // Keep the actions reachable at the minimum window width.
            ClipboardPinLabel.Visibility = HotkeyLabel.Visibility =
                args.NewSize.Width < 772 ? Visibility.Collapsed : Visibility.Visible;
        };
        Root.ActualThemeChanged += (_, _) => RefreshSurface();
        Root.Loaded += (_, _) =>
        {
            SizeTitleBar();
            Root.XamlRoot.Changed += (_, _) =>
            {
                if (!_closed && Root.XamlRoot.RasterizationScale != _scale) SizeTitleBar();
            };
            RefreshSurface();
            _firstLoad.TrySetResult();
        };
        var shortcut = new KeyboardAccelerator { Modifiers = VirtualKeyModifiers.Control, Key = (VirtualKey)188 };
        shortcut.Invoked += (_, args) =>
        {
            if (_busy || _exiting || _editor?.Typing == true) return;
            args.Handled = true;
            Run(ShowAppearanceAsync);
        };
        Root.KeyboardAccelerators.Add(shortcut);
        ApplyAppearance(_lifetime.Appearance);
        SyncShortcuts();
    }

    private void WindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPresenterChange || args.DidSizeChange) SizeTitleBar();
    }

    private void SizeTitleBar()
    {
        if (_closed || Root.XamlRoot is not { } root) return;
        _scale = root.RasterizationScale;
        bool restored = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored };
        var (height, padding) = WindowLifetime.CaptionLayout(AppWindow.TitleBar.Height, _scale, restored);
        Root.RowDefinitions[0].Height = new GridLength(height);
        DragBar.Padding = new Thickness(0, 0, 0, padding);
    }

    private void SystemColorsChanged(UISettings sender, object args) => RefreshSystemAppearance();

    private void RefreshSystemAppearance() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_closed) return;
        if (_appearanceDialog is { } dialog) dialog.RefreshSystemColor(SystemRgb);
        else ApplyAppearance(_lifetime.Appearance);
        // A system change during a preview must only write the previously saved choice.
        if (_lifetime.Appearance is { Scheme: "System", FollowIcon: true }) SyncShortcuts();
    });

    private void ShortcutIconFailed() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_closed) Report("部分快捷方式图标未能同步，请检查快捷方式是否可写。");
    });

    private void SyncShortcuts()
    {
        var saved = _lifetime.Appearance;
        _shortcutIcons.Apply(saved.FollowIcon ? saved.Resolve(SystemRgb) : null);
    }

    private void ApplyAppearance(AppearanceSettings settings)
    {
        AppTheme.Set(settings, SystemRgb, _accessibility.HighContrast);
        Root.RequestedTheme = AppTheme.Mode;
        _themeIcons.Apply(settings.FollowIcon ? ThemePalette.Current.Rgb : null);
        Hero.ApplyAccent(AppTheme.ArtColor);
        RefreshSurface();
        PinManager.RefreshAppearance();
    }

    private void RefreshSurface()
    {
        if (_closed) return;
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        bool contrast = _accessibility.HighContrast;
        AppTheme.UpdateBrushes(dark, contrast);
        var color = AppTheme.Accent(dark);
        var ink = contrast ? System.Drawing.SystemColors.Highlight : color;
        AppearanceButton.Foreground = AppTheme.Brush(ink);
        var accent = AppTheme.ArtColor.HasValue;
        Root.Background = accent ? AppTheme.Brush(Color.FromArgb(dark ? 27 : 19, color)) : null;
        Windows.UI.Color Tint(int alpha, int fallback)
        {
            var rgb = accent ? color : ThemePalette.FromRgb((uint)fallback);
            return AppTheme.ToUI(Color.FromArgb(contrast ? 0 : alpha, rgb));
        }
        TintStart.Color = Tint(4, 0x3077FF);
        TintCenter.Color = Tint(accent ? 22 : 16, 0x0398FF);
        TintEnd.Color = Tint(3, 0x62E8FC);
        UpdateCaption();
        _editor?.RefreshToolbar();
    }

    private void Appearance_Click(object sender, RoutedEventArgs e) => Run(ShowAppearanceAsync);

    private async Task ShowAppearanceAsync()
    {
        await BringForwardAsync();
        var dialog = new AppearanceDialog(_lifetime.Appearance, SystemRgb, ApplyAppearance)
        {
            XamlRoot = Root.XamlRoot
        };
        _appearanceDialog = dialog;
        try
        {
            await dialog.ShowAsync();
            if (!dialog.Saved) return;
            var updated = _lifetime with { Appearance = dialog.Settings };
            if (!updated.TrySave())
            {
                Report("无法保存个性化设置，已恢复原来的外观。");
                return;
            }
            _lifetime = updated;
            SyncShortcuts();
        }
        finally
        {
            _appearanceDialog = null;
            if (!_closed) ApplyAppearance(_lifetime.Appearance);
        }
    }

    private void DisposeAppearance()
    {
        _systemColors.ColorValuesChanged -= SystemColorsChanged;
        _shortcutIcons.Failed -= ShortcutIconFailed;
        _shortcutIcons.Dispose();
        _themeIcons.Dispose();
        AppWindow.Changed -= WindowChanged;
    }
}
