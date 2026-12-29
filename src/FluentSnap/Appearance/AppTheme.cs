using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Color = System.Drawing.Color;

namespace FluentSnap;

internal static class AppTheme
{
    internal static ElementTheme Mode { get; private set; }
    internal static uint? ArtColor { get; private set; }
    internal static Color Accent(bool dark) => dark ? ThemePalette.Current.Dark : ThemePalette.Current.Light;
    internal static Color OnAccent(bool dark) => dark ? Color.FromArgb(15, 24, 35) : Color.White;
    internal static Windows.UI.Color ToUI(Color color) => Windows.UI.Color.FromArgb(color.A, color.R, color.G, color.B);
    internal static SolidColorBrush Brush(Color color) => new(ToUI(color));

    internal static void Set(AppearanceSettings settings, uint systemRgb, bool contrast)
    {
        ThemePalette.Current = new(settings, systemRgb);
        Mode = contrast ? ElementTheme.Default : settings.Mode switch
        {
            ThemeMode.Dark => ElementTheme.Dark,
            ThemeMode.Light => ElementTheme.Light,
            _ => ElementTheme.Default
        };
        ArtColor = contrast || settings.Scheme == "Classic" ? null : ThemePalette.Current.Rgb;
    }

    // Retain the brush instances already referenced by loaded control templates.
    internal static void UpdateBrushes(bool dark, bool contrast)
    {
        var resources = Application.Current.Resources;
        var accent = contrast ? System.Drawing.SystemColors.Highlight : Accent(dark);
        var foreground = contrast ? System.Drawing.SystemColors.HighlightText : OnAccent(dark);
        var hover = contrast ? accent : ThemePalette.Mix(accent, dark ? Color.White : Color.Black, 0.13);
        var pressed = contrast ? accent : ThemePalette.Mix(accent, dark ? Color.White : Color.Black, 0.22);
        void SetBrush(string key, Color value)
        {
            if (resources.TryGetValue(key, out var item) && item is SolidColorBrush brush)
                brush.Color = ToUI(value);
        }
        SetBrush("TextControlBorderBrushFocused", accent);
        SetBrush("TextControlSelectionHighlightColor", contrast ? accent : Accent(false));
        foreach (var (suffix, background) in new[] { ("", accent), ("PointerOver", hover), ("Pressed", pressed) })
        {
            SetBrush("AccentButtonBackground" + suffix, background);
            SetBrush("AccentButtonForeground" + suffix, foreground);
            SetBrush("ToggleButtonBackgroundChecked" + suffix, background);
            SetBrush("ToggleButtonForegroundChecked" + suffix, foreground);
            SetBrush("ToggleSwitchFillOn" + suffix, background);
            SetBrush("ToggleSwitchStrokeOn" + suffix, background);
            SetBrush("ToggleSwitchKnobFillOn" + suffix, foreground);
            SetBrush("SliderTrackValueFill" + suffix, background);
        }
    }
}
