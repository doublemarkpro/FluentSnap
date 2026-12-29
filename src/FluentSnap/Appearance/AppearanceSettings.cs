using System.Drawing;
using System.Globalization;

namespace FluentSnap;

internal enum ThemeMode { System, Light, Dark }

internal sealed record AppearanceSettings
{
    public ThemeMode Mode { get; init; }
    public string Scheme { get; init; } = "Classic";
    public uint CustomRgb { get; init; } = 0x5619A5;
    public bool FollowIcon { get; init; }

    // Use the same names and day/night pairs as FluentFind.
    internal static readonly (string Id, string Name, uint Light, uint Dark)[] Choices =
    [
        ("Classic", "经典", 0x0067C0, 0x80C8FF),
        ("Ocean", "海风", 0x006D91, 0x63D6FF),
        ("Jade", "青瓷", 0x00776C, 0x58DECA),
        ("Forest", "松林", 0x32733E, 0x8EDB91),
        ("Parchment", "暖砂", 0xA64F00, 0xFFB762),
        ("Blossom", "樱花", 0xB32557, 0xFF90B7),
        ("Lilac", "紫藤", 0x7140BB, 0xC3A1FF),
        ("Graphite", "石墨", 0x485B74, 0xB6C8DE),
        ("System", "系统色", 0, 0),
        ("Custom", "自定义", 0, 0)
    ];

    internal AppearanceSettings Normalize() => this with
    {
        Mode = Enum.IsDefined(Mode) ? Mode : ThemeMode.System,
        Scheme = Choices.Any(c => c.Id == Scheme) ? Scheme : "Classic",
        CustomRgb = CustomRgb <= 0xFFFFFF ? CustomRgb : 0x5619A5
    };

    internal uint Resolve(uint systemRgb) => Scheme switch
    {
        "Custom" => CustomRgb,
        "System" => systemRgb,
        _ => Choices.First(c => c.Id == Scheme).Light
    };

    internal static bool TryParseHex(string text, out uint rgb)
    {
        rgb = 0;
        var value = text.Trim().AsSpan();
        if (value.StartsWith("#")) value = value[1..];
        return value.Length == 6 && uint.TryParse(value, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb);
    }
}

// A single immutable snapshot also supplies GDI colors on the capture and pin threads.
internal sealed class ThemePalette
{
    internal static volatile ThemePalette Current = new(new(), 0);
    internal readonly uint Rgb;
    internal readonly Color Light, Dark, Hover, Tint;

    internal ThemePalette(AppearanceSettings settings, uint systemRgb)
    {
        Rgb = settings.Resolve(systemRgb);
        var scheme = AppearanceSettings.Choices.First(c => c.Id == settings.Scheme);
        Light = Readable(FromRgb(Rgb), false);
        Dark = Readable(FromRgb(scheme.Dark == 0 ? Rgb : scheme.Dark), true);
        Hover = Mix(Light, Color.Black, 0.13);
        Tint = Mix(Color.White, Light, 0.12);
    }

    internal static Color FromRgb(uint rgb) => Color.FromArgb(unchecked((int)(0xFF000000 | rgb)));

    internal static Color Mix(Color color, Color toward, double amount)
    {
        int Channel(byte a, byte b) => (int)Math.Round(a + (b - a) * amount);
        return Color.FromArgb(Channel(color.R, toward.R), Channel(color.G, toward.G), Channel(color.B, toward.B));
    }

    internal static double Luminance(Color value)
    {
        static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(value.R / 255d) + 0.7152 * Linear(value.G / 255d) + 0.0722 * Linear(value.B / 255d);
    }

    // Preserve the chosen RGB for icons and the picker. Only adjust the display color.
    private static Color Readable(Color source, bool dark)
    {
        bool Enough(Color c) => dark ? Luminance(c) >= 0.36 : Luminance(c) <= 0.158;
        if (Enough(source)) return source;
        var target = dark ? Color.White : Color.Black;
        int lo = 1, hi = 255;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Enough(Mix(source, target, mid / 255d))) hi = mid;
            else lo = mid + 1;
        }
        return Mix(source, target, lo / 255d);
    }
}
