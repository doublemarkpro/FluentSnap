using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Color = System.Drawing.Color;

namespace FluentSnap.Controls;

public sealed partial class AppearanceDialog : ContentDialog
{
    private readonly Action<AppearanceSettings> _preview;
    private readonly List<ThemeCard> _cards = [];
    private uint _systemRgb;
    private bool _editing, _updating;
    internal bool Saved { get; private set; }
    internal AppearanceSettings Settings { get; private set; }

    internal AppearanceDialog(AppearanceSettings settings, uint systemRgb, Action<AppearanceSettings> preview)
    {
        InitializeComponent();
        _preview = preview;
        _systemRgb = systemRgb;
        Settings = settings;
        RequestedTheme = AppTheme.Mode;
        foreach (var choice in AppearanceSettings.Choices)
        {
            var id = choice.Id;
            var card = new ThemeCard(choice.Name);
            Grid.SetRow(card.Button, _cards.Count / 5);
            Grid.SetColumn(card.Button, _cards.Count % 5);
            card.Button.Click += (_, _) =>
            {
                if (id == "Custom") ShowPicker(Settings.CustomRgb);
                else Change(Settings with { Scheme = id });
            };
            _cards.Add(card);
            Cards.Children.Add(card.Button);
        }
        Loaded += (_, _) => Refresh();
        ActualThemeChanged += (_, _) => Refresh();
        Closing += (_, args) =>
        {
            if (!_editing) return;
            args.Cancel = true;
            ShowOptions();
        };
        Refresh();
    }

    internal void RefreshSystemColor(uint rgb)
    {
        _systemRgb = rgb;
        Change(Settings);
    }

    private void Change(AppearanceSettings settings)
    {
        Settings = settings;
        _preview(settings);
        RequestedTheme = AppTheme.Mode;
        Refresh();
    }

    private void Refresh()
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        var accent = AppTheme.Accent(dark);
        var selected = AppTheme.Brush(accent);
        var ink = AppTheme.Brush(AppTheme.OnAccent(dark));
        var clear = AppTheme.Brush(Color.Transparent);
        Commit.Background = selected;
        Commit.Foreground = ink;
        foreach (var button in new[] { ModeSystem, ModeLight, ModeDark })
        {
            bool active = Settings.Mode.ToString() == (string)button.Tag;
            button.Background = active ? selected : clear;
            if (active) button.Foreground = ink;
            else button.ClearValue(Control.ForegroundProperty);
            AutomationProperties.SetItemStatus(button, active ? "已选中" : "");
        }
        FollowIcon.IsOn = Settings.FollowIcon;
        var rgb = Settings.Resolve(_systemRgb);
        IconPreview.Source = ThemeIcons.LogoSource(Settings.FollowIcon ? rgb : null);
        SampleDot.Fill = AppTheme.Brush(ThemePalette.FromRgb(rgb));
        HexLabel.Text = $"#{rgb:X6}";
        for (int i = 0; i < _cards.Count; i++)
        {
            var choice = AppearanceSettings.Choices[i];
            var palette = new ThemePalette(Settings with { Scheme = choice.Id }, _systemRgb);
            _cards[i].Show(dark, dark ? palette.Dark : palette.Light, choice.Id == Settings.Scheme);
        }
    }

    private void Mode_Click(object sender, RoutedEventArgs args) =>
        Change(Settings with { Mode = Enum.Parse<ThemeMode>((string)((Button)sender).Tag) });

    private void FollowIcon_Toggled(object sender, RoutedEventArgs args)
    {
        if (Settings != null && Settings.FollowIcon != FollowIcon.IsOn)
            Change(Settings with { FollowIcon = FollowIcon.IsOn });
    }

    private void Reset_Click(object sender, RoutedEventArgs args) => Change(new());

    private void EditColor_Click(object sender, RoutedEventArgs args) => ShowPicker(Settings.Resolve(_systemRgb));

    private void ShowPicker(uint rgb)
    {
        Heading.Text = "自定义配色";
        Commit.Content = "应用配色";
        CancelButton.Content = "返回";
        Options.Visibility = Reset.Visibility = Visibility.Collapsed;
        PickerView.Visibility = Visibility.Visible;
        _editing = true;
        var color = AppTheme.ToUI(ThemePalette.FromRgb(rgb));
        Picker.Color = color;
        ShowColor(color);
    }

    private void Picker_Changed(ColorPicker sender, ColorChangedEventArgs args)
    {
        if (_editing && !_updating) ShowColor(args.NewColor);
    }

    private void ShowColor(Windows.UI.Color color)
    {
        _updating = true;
        Hex.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        Preview.Background = new SolidColorBrush(color);
        Commit.IsEnabled = true;
        Help.Text = "按钮亮度会随外观调整，以保持文字清晰。";
        _updating = false;
    }

    private void Hex_Changed(object sender, TextChangedEventArgs args)
    {
        if (!_editing || _updating) return;
        Commit.IsEnabled = AppearanceSettings.TryParseHex(Hex.Text, out var rgb);
        if (!Commit.IsEnabled)
        {
            Help.Text = "请输入六位色值，例如 #5619A5。";
            return;
        }
        Help.Text = "按钮亮度会随外观调整，以保持文字清晰。";
        _updating = true;
        var color = AppTheme.ToUI(ThemePalette.FromRgb(rgb));
        Preview.Background = new SolidColorBrush(color);
        Picker.Color = color;
        _updating = false;
    }

    private void ShowOptions()
    {
        _editing = false;
        PickerView.Visibility = Visibility.Collapsed;
        Options.Visibility = Reset.Visibility = Visibility.Visible;
        Heading.Text = "个性化";
        Commit.Content = "保存";
        CancelButton.Content = "取消";
        Commit.IsEnabled = true;
        EditColor.Focus(FocusState.Programmatic);
    }

    private void Cancel_Click(object sender, RoutedEventArgs args)
    {
        if (_editing) ShowOptions();
        else Hide();
    }

    private void Commit_Click(object sender, RoutedEventArgs args)
    {
        if (_editing)
        {
            if (!AppearanceSettings.TryParseHex(Hex.Text, out var rgb)) return;
            Change(Settings with { Scheme = "Custom", CustomRgb = rgb });
            ShowOptions();
            return;
        }
        Saved = true;
        Hide();
    }

    private sealed class ThemeCard
    {
        internal Button Button { get; }
        private readonly Border _window = new() { Height = 29, CornerRadius = new(4), Padding = new(5, 5, 5, 4) };
        private readonly Border _action = new() { CornerRadius = new(2), Width = 19, Height = 7, HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Border _line = new() { CornerRadius = new(2), Height = 3, Margin = new(0, 5, 8, 0), Opacity = .46 };
        private readonly Border _frame = new() { BorderThickness = new(2), CornerRadius = new(8), Padding = new(4, 4, 4, 3) };
        private readonly FontIcon _check = new() { Glyph = "\uE73E", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };

        internal ThemeCard(string name)
        {
            _window.Child = new StackPanel { Children = { new Grid { Children = { _action, _check } }, _line } };
            _frame.Child = new StackPanel
            {
                Spacing = 3,
                Children = { _window, new TextBlock { Text = name, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center } }
            };
            Button = new Button
            {
                CornerRadius = new(8), BorderThickness = new(0), Padding = new(0), Content = _frame,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetName(Button, name);
        }

        internal void Show(bool dark, Color accent, bool selected)
        {
            var ink = AppTheme.Brush(accent);
            _window.Background = AppTheme.Brush(ThemePalette.Mix(dark ? Color.FromArgb(26, 28, 33) : Color.White, accent, .19));
            _check.Foreground = _action.Background = _line.Background = ink;
            _check.Opacity = selected ? 1 : 0;
            _frame.BorderBrush = selected ? ink : null;
            _frame.Background = selected ? AppTheme.Brush(Color.FromArgb(22, accent)) : null;
            AutomationProperties.SetItemStatus(Button, selected ? "已选中" : "");
        }
    }
}
