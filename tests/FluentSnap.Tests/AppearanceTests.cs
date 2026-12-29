using System.Drawing;
using System.Text.Json;
using FluentSnap;

internal static class AppearanceTests
{
    internal static void Run()
    {
        static void Require(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }

        var legacy = WindowLifetime.Parse("""{"CloseToTray":false}""");
        Require(!legacy.CloseToTray && legacy.Appearance == new AppearanceSettings(), "Existing settings must keep their close behavior.");
        var saved = legacy with { Appearance = new() { Mode = ThemeMode.Dark, Scheme = "Custom", FollowIcon = true, CustomRgb = 0x12ABCD } };
        Require(WindowLifetime.Parse(JsonSerializer.Serialize(saved)) == saved, "Theme not restored");
        Require(WindowLifetime.Parse("""{"Appearance":{"Scheme":"Unknown","Mode":15,"CustomRgb":99999999}}""").Appearance ==
                new AppearanceSettings(), "Invalid values should fall back to defaults");
        Require(WindowLifetime.Parse("""{"Appearance":null}""").Appearance == new AppearanceSettings(), "Null appearance");
        Console.WriteLine("PASS AppearanceSettingsCompatibility");

        foreach (string text in new[] { "#12aBcD", " 12ABcd ", "12ABCD" })
            Require(AppearanceSettings.TryParseHex(text, out uint value) && value == 0x12ABCD, "Invalid RGB conversion");
        foreach (string text in new[] { "#123", "red", "1234567", "#11223Z", "", "#12345678", "##123456" })
            Require(!AppearanceSettings.TryParseHex(text, out _), "Accepted invalid color " + text);
        var system = saved.Appearance with { Scheme = "System" };
        Require(system.Resolve(0xB82F41) == 0xB82F41 && system.Resolve(0xFA9900) == 0xFA9900 &&
            (system with { Scheme = "Custom" }).Resolve(0xFFFFFF) == 0x12ABCD, "Lost custom color");
        Console.WriteLine("PASS UserAndSystemColors");

        foreach (var scheme in AppearanceSettings.Choices)
        foreach (uint rgb in new uint[] { 0, 0xFFFFFF, 0x777777, 0xFF00FF, 0x00FF00, 0x0000FF, 0xFFFF00, 0x002207 })
        {
            var settings = new AppearanceSettings { Scheme = scheme.Id, CustomRgb = rgb };
            var palette = new ThemePalette(settings, rgb);
            Require(palette.Rgb == settings.Resolve(rgb), "Display adjustments changed the original RGB");
            var light = ThemePalette.Luminance(palette.Light);
            var dark = ThemePalette.Luminance(palette.Dark);
            Require(1.05 / (light + 0.05) >= 4.5 && (dark + .05) / .075 >= 4.5, "Button contrast lost");
        }
        Console.WriteLine("PASS ThemeContrast");

        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
        foreach (bool restored in new[] { false, true })
        foreach (int dip in new[] { 32, 48 })
        {
            int pixels = (int)(dip * scale);
            var layout = WindowLifetime.CaptionLayout(pixels, scale, restored);
            var center = (restored ? 1 : 0) + (layout.Height - layout.BottomPadding) * scale / 2;
            Require(Math.Abs(pixels / 2d - center) < 0.01, "Title and caption button centers differ");
        }
        Require(WindowLifetime.CaptionLayout(0, 1.5, false).Height == 32, "Missing initial caption metrics");
        Console.WriteLine("PASS TitleBarDpiAlignment");

        byte[] themed = ThemeIconArtwork.CreateIco(0xAE183F);
        // Inspect the embedded PNGs directly. System.Drawing.Icon can select
        // a smaller frame for the special 256 px (zero in the ICO header) entry.
        int[] sizes = [16, 20, 24, 28, 32, 40, 48, 64, 80, 96, 128, 256];
        Require(BitConverter.ToUInt16(themed, 4) == sizes.Length, "Incomplete ICO");
        for (int i = 0; i < sizes.Length; i++)
        {
            int size = sizes[i], entry = 6 + i * 16;
            Require(themed[entry] == size % 256 && themed[entry + 1] == size % 256, "Missing icon size " + size);
            using var original = new MemoryStream(ThemeIconArtwork.Png(size, null));
            using var blue = new Bitmap(original);
            using var recolored = new MemoryStream(themed, BitConverter.ToInt32(themed, entry + 12),
                BitConverter.ToInt32(themed, entry + 8));
            using var rose = new Bitmap(recolored);
            Require(rose.Width == size && rose.Height == size, "Wrong PNG size");
            int red = 0;
            for (int y = 0; y < rose.Height; y++)
            for (int x = 0; x < rose.Width; x++)
            {
                var a = blue.GetPixel(x, y);
                var b = rose.GetPixel(x, y);
                Require(a.A == b.A, "Themed icon changed its outline");
                if (a.R == 255 && a.G == 255 && a.B == 255 && a.A == 255)
                    Require(a.ToArgb() == b.ToArgb(), "White mark was tinted");
                if (b.A == 255 && b.R > b.B + 30) red++;
            }
            Require(red > size * size / 8, "Icon did not pick up the selected hue");
        }
        Console.WriteLine("PASS ThemedIconsKeepGeometry");
    }
}
