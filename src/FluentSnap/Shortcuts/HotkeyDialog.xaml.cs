using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace FluentSnap;

public sealed partial class HotkeyDialog : ContentDialog
{
    private readonly HotkeyBindings _bindings;
    private readonly Dictionary<HotkeyAction, Button> _editors = [];
    private Dictionary<HotkeyAction, KeyChord?> _draft;
    private HotkeyAction? _listening;
    private HotkeyAction _manual;

    internal HotkeyDialog(HotkeyBindings bindings)
    {
        InitializeComponent();
        _bindings = bindings;
        _draft = new(bindings.Requested);
        FinalKey.ItemsSource = KeyChord.SupportedKeys.Select(KeyChord.KeyName).ToArray();
        foreach (var action in HotkeyBindings.Actions) AddRow(action);
        Refresh(initialWarning: bindings.Warning);
    }

    private void AddRow(HotkeyAction action)
    {
        string name = HotkeyBindings.Label(action);
        var row = new Grid { ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Height = 34, HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(4, 0, 4, 0), CornerRadius = new CornerRadius(5)
        };
        Grid.SetColumn(button, 1);
        row.Children.Add(button);
        _editors[action] = button;
        button.Click += (_, _) =>
        {
            _listening = action;
            button.Focus(FocusState.Programmatic);
            button.Content = "请按组合键…";
            button.BorderBrush = Recording.Foreground;
            Hint.Visibility = Warning.Visibility = Visibility.Collapsed;
            Recording.Visibility = Visibility.Visible;
        };
        button.PreviewKeyDown += Listen;
        button.LostFocus += (_, _) =>
        {
            if (_listening == action) Refresh();
        };

        Button Icon(string glyph, string hint, int column)
        {
            var control = new Button
            {
                Content = new FontIcon { Glyph = glyph, FontSize = 13 },
                Style = (Style)DialogBody.Resources["ShortcutIcon"]
            };
            ToolTipService.SetToolTip(control, hint);
            AutomationProperties.SetName(control, hint);
            Grid.SetColumn(control, column);
            row.Children.Add(control);
            return control;
        }
        var manual = Icon("\uE70D", $"手动设置{name}", 2);
        manual.Click += (_, _) =>
        {
            _manual = action;
            ManualTitle.Text = $"设置{name}快捷键";
            var chord = _draft[action] ?? HotkeyBindings.Defaults()[action]!.Value;
            Ctrl.IsChecked = chord.Modifiers.HasFlag(KeyModifiers.Ctrl);
            Alt.IsChecked = chord.Modifiers.HasFlag(KeyModifiers.Alt);
            Shift.IsChecked = chord.Modifiers.HasFlag(KeyModifiers.Shift);
            FinalKey.SelectedIndex = Math.Max(0, Array.IndexOf(KeyChord.SupportedKeys, chord.Key));
            ManualHint.Visibility = Visibility.Collapsed;
            ManualPicker.ShowAt(manual);
        };
        Icon("\uE711", $"清除{name}快捷键", 3).Click += (_, _) => Set(action, null);
        Rows.Children.Add(row);
    }

    private void UseManual(object sender, RoutedEventArgs e)
    {
        if (FinalKey.SelectedIndex < 0) return;
        KeyModifiers modifiers = 0;
        if (Ctrl.IsChecked == true) modifiers |= KeyModifiers.Ctrl;
        if (Alt.IsChecked == true) modifiers |= KeyModifiers.Alt;
        if (Shift.IsChecked == true) modifiers |= KeyModifiers.Shift;
        var chord = new KeyChord(modifiers, KeyChord.SupportedKeys[FinalKey.SelectedIndex]);
        if (chord.Validate() is { } issue)
        {
            ManualHint.Text = issue;
            ManualHint.Visibility = Visibility.Visible;
            return;
        }
        Set(_manual, chord);
        ManualPicker.Hide();
    }

    private void Listen(object sender, KeyRoutedEventArgs e)
    {
        if (_listening is not { } action || e.Key == VirtualKey.Tab) return;
        e.Handled = true;
        if (e.Key is VirtualKey.Control or VirtualKey.Menu or VirtualKey.Shift or VirtualKey.LeftControl
            or VirtualKey.RightControl or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.LeftMenu
            or VirtualKey.RightMenu or VirtualKey.LeftWindows or VirtualKey.RightWindows)
            return;
        if (e.Key == VirtualKey.Escape) { Refresh(); return; }
        if (e.Key is VirtualKey.Back or VirtualKey.Delete) { Set(action, null); return; }
        static bool Down(VirtualKey key) =>
            InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        if (Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows))
        {
            Note("请使用 Ctrl、Alt、Shift 或功能键。", true);
            return;
        }
        KeyModifiers modifiers = 0;
        if (Down(VirtualKey.Control)) modifiers |= KeyModifiers.Ctrl;
        if (Down(VirtualKey.Menu)) modifiers |= KeyModifiers.Alt;
        if (Down(VirtualKey.Shift)) modifiers |= KeyModifiers.Shift;
        Record(new KeyChord(modifiers, e.OriginalKey));
    }

    internal void Record(KeyChord chord)
    {
        if (_listening is not { } action) return;
        if (chord.Validate() is { } issue) Note(issue, true);
        else Set(action, chord);
    }

    private void Set(HotkeyAction action, KeyChord? chord)
    {
        _draft[action] = chord;
        Refresh(action);
    }

    private void Refresh(HotkeyAction? edited = null, string? initialWarning = null)
    {
        _listening = null;
        string? problem = null;
        foreach (var (action, button) in _editors)
        {
            var issue = _bindings.Check(action, _draft);
            var text = _draft[action]?.ToString() ?? "未设置";
            button.Content = text;
            AutomationProperties.SetName(button, $"{HotkeyBindings.Label(action)}，{text}");
            if (issue == null) button.ClearValue(BorderBrushProperty);
            else
            {
                button.BorderBrush = Warning.Foreground;
                if (problem == null || action == edited) problem = issue;
            }
        }
        problem ??= initialWarning;
        Note(problem ?? "保存后立即生效。点击 × 可以停用对应的全局快捷键。", problem != null);
    }

    private void Note(string message, bool error = false)
    {
        Recording.Visibility = Visibility.Collapsed;
        Warning.Visibility = error ? Visibility.Visible : Visibility.Collapsed;
        Hint.Visibility = error ? Visibility.Collapsed : Visibility.Visible;
        (error ? Warning : Hint).Text = message;
    }

    private void Reset(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        args.Cancel = true;
        _draft = HotkeyBindings.Defaults();
        Refresh();
    }

    private void Save(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_bindings.Apply(_draft) is not { } issue) return;
        args.Cancel = true;
        Refresh(initialWarning: issue);
    }
}
