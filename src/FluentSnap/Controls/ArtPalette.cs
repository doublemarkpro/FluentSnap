using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using DrawingColor = System.Drawing.Color;

namespace FluentSnap.Controls;

// Track the original colors of the inline vector art once. Repeated previews
// and Cancel always start with the XAML artwork, with no cumulative color shift.
internal sealed class ArtPalette
{
    private readonly List<(Color Original, Action<Color> Set)> _colors = [];

    internal ArtPalette(Canvas scene) => Track(scene);

    private void Track(Canvas canvas)
    {
        foreach (var item in canvas.Children)
        {
            if (item is Canvas layer) Track(layer);
            if (item is Shape shape)
            {
                Track(shape.Fill);
                Track(shape.Stroke);
            }
        }
    }

    private void Track(Brush? brush)
    {
        if (brush is SolidColorBrush solid)
            _colors.Add((solid.Color, c => solid.Color = c));
        if (brush is GradientBrush gradient)
            foreach (var stop in gradient.GradientStops)
                _colors.Add((stop.Color, c => stop.Color = c));
    }

    internal void Apply(uint? rgb)
    {
        foreach (var (original, set) in _colors)
            set(rgb is uint color ? Tint(original, color) : original);
    }

    internal static Color Tint(Color source, uint rgb)
    {
        // White highlights and the warm sun stay unchanged. Rotate the other
        // hues around the original 212° blue, keeping the separate cyan hills.
        if (source.B <= source.R) return source;
        var seed = DrawingColor.FromArgb((int)rgb);
        var original = DrawingColor.FromArgb(source.R, source.G, source.B);
        static int Chroma(DrawingColor c) =>
            Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));

        double hue = seed.GetHue() + (original.GetHue() - 212) * .7;
        double radius = Chroma(original) * .5 * Math.Min(1, Chroma(seed) / 96d);
        double center = original.GetBrightness() * 255;
        double Channel(int offset)
        {
            double k = (offset + hue / 30 + 12) % 12;
            return center - radius * Math.Clamp(Math.Min(k - 3, 9 - k), -1, 1);
        }
        double r = Channel(0), g = Channel(8), b = Channel(4);

        // Yellow and green at the same HSL lightness can wash out the white
        // arrow. Scale toward black/white to retain the drawing's original luma.
        static double Luma(double r, double g, double b) => .213 * r + .715 * g + .072 * b;
        double target = Luma(source.R, source.G, source.B);
        double current = Luma(r, g, b);
        byte Balance(double value) => (byte)Math.Clamp(Math.Round(current > target
            ? value * target / current
            : 255 - (255 - value) * (255 - target) / (255 - current)), 0, 255);
        return Color.FromArgb(source.A, Balance(r), Balance(g), Balance(b));
    }
}
