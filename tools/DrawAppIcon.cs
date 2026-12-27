#:property TargetFramework=net10.0-windows
#:property UseWindowsForms=true
#:property PublishAot=false

// From the repository root on Windows: dotnet run --file tools/DrawAppIcon.cs
// Stand-alone asset tool. No application assembly or external artwork is used.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

const string assets = "src/FluentSnap/Assets";
if (!Directory.Exists(assets)) throw new DirectoryNotFoundException("Run from the FluentSnap repository root.");
Directory.CreateDirectory("artifacts/qa");
int[] sizes = [16, 20, 24, 28, 32, 40, 48, 64, 80, 96, 128, 256];
var icons = sizes.ToDictionary(size => size, DrawIcon);
icons[80].Save($"{assets}/Logo.png", ImageFormat.Png);
WriteIcon($"{assets}/FluentSnap.ico", icons);
Preview("artifacts/qa/icon-preview.png", icons);
foreach (var icon in icons.Values) icon.Dispose();

static Color RGB(int hex, int opacity = 255) => Color.FromArgb(opacity, Color.FromArgb(hex));

static Bitmap DrawIcon(int size)
{
    // Draw a 64-unit vector design. Adjust the bracket stroke and placement on
    // the smallest pixel grids, then area-sample premultiplied color at 8x.
    const int samples = 8;
    using var hi = new Bitmap(size * samples, size * samples, PixelFormat.Format32bppPArgb);
    using var g = Graphics.FromImage(hi);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    g.ScaleTransform(hi.Width / 64f, hi.Height / 64f);
    float margin = size <= 24 ? 1 : 2;
    using var tile = new GraphicsPath();
    tile.AddRoundedRectangle(new RectangleF(margin, margin, 64 - 2 * margin, 64 - 2 * margin), new SizeF(22, 22));
    if (size >= 32)
    {
        for (int layer = 0; layer < 5; layer++)
        {
            using var shade = new SolidBrush(RGB(0x0C266B, 13));
            g.TranslateTransform(0, .4f);
            g.FillPath(shade, tile);
        }
        g.TranslateTransform(0, -2);
    }
    using var baseColor = new LinearGradientBrush(new PointF(8, -4), new PointF(56, 68), Color.Empty, Color.Empty)
    {
        InterpolationColors = new ColorBlend
        {
            Colors = [RGB(0x42E2FB), RGB(0x0693E9), RGB(0x095FE3), RGB(0x2535CA)],
            Positions = [0, .31f, .66f, 1]
        }
    };
    g.FillPath(baseColor, tile);

    // The two intersecting curves add depth without crossing the outer silhouette.
    var state = g.Save();
    g.SetClip(tile);
    using var arc = new GraphicsPath();
    arc.AddBezier(-1, 33, 26, 38, 39, 17, 67, 19);
    arc.AddLine(67, 19, 67, 66);
    arc.AddLine(67, 66, -1, 66);
    using var light = new LinearGradientBrush(new PointF(-2, 0), new PointF(66, 0), RGB(0x91FFFF, 80), RGB(0x53DDFF, 4));
    g.FillPath(light, arc);
    arc.Reset();
    arc.AddBezier(-2, 52, 24, 29, 39, 58, 67, 26);
    arc.AddLine(67, 26, 67, 66);
    arc.AddLine(67, 66, -2, 66);
    using var fold = new LinearGradientBrush(new PointF(-2, 0), new PointF(66, 0), RGB(0x1557E1, 148), RGB(0x6D95FF, 52));
    g.FillPath(fold, arc);
    using var rim = new LinearGradientBrush(new PointF(0, 0), new PointF(0, 64), RGB(0xFFFFFF, 122), RGB(0x0B30AE, 100));
    using var edge = new Pen(rim, 1.3f);
    g.DrawPath(edge, tile);
    g.Restore(state);

    float w = size switch { 16 => 8, 20 => 6.4f, 24 => 5.33f, 28 => 4.57f, 32 => 6, _ => 4.8f };
    float inset = size switch { 16 => 12, 20 => 12.8f, 24 => 13.33f, 32 => 13, _ => 13.5f };
    float tip = size == 16 ? 20 : 23;
    using var corner = new GraphicsPath();
    corner.AddLine(inset, tip, inset, inset + 4);
    corner.AddArc(inset, inset, 8, 8, 180, 90);
    corner.AddLine(inset + 4, inset, tip, inset);

    using var bolt = new GraphicsPath();
    bolt.AddPolygon([new PointF(36.8f, 18.6f), new PointF(21.8f, 33.8f), new PointF(31.0f, 33.8f),
        new PointF(27.2f, 45.4f), new PointF(42.2f, 30.2f), new PointF(33, 30.2f)]);
    void Glyph(Brush fill, bool facet = false)
    {
        if (!facet)
        {
            using var stroke = new Pen(fill, w) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            for (int i = 0; i < 4; i++)
            {
                g.DrawPath(stroke, corner);
                g.TranslateTransform(32, 32);
                g.RotateTransform(90);
                g.TranslateTransform(-32, -32);
            }
        }
        using var soften = new Pen(fill, size <= 24 ? 2.7f : 2.1f) { LineJoin = LineJoin.Round };
        g.FillPath(fill, bolt);
        g.DrawPath(soften, bolt);
    }
    using var shadow = new SolidBrush(RGB(0x002086, 64));
    g.TranslateTransform(0, 1);
    Glyph(shadow);
    g.TranslateTransform(0, -1);
    Glyph(Brushes.White);
    if (size >= 40)
    {
        using var cyan = new LinearGradientBrush(new PointF(0, 28), new PointF(0, 48), RGB(0x7AE7FF), RGB(0xF8FFFF));
        using var split = new GraphicsPath();
        split.AddPolygon([new PointF(18, 35), new PointF(46, 29), new PointF(46, 49), new PointF(18, 49)]);
        g.SetClip(split);
        Glyph(cyan, true);
    }
    g.Flush();
    var bitmap = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
    var pixels = hi.LockBits(new Rectangle(Point.Empty, hi.Size), ImageLockMode.ReadOnly, hi.PixelFormat);
    var output = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.WriteOnly, bitmap.PixelFormat);
    byte[] src = new byte[pixels.Stride * hi.Height], dst = new byte[output.Stride * size];
    Marshal.Copy(pixels.Scan0, src, 0, src.Length);
    for (int y = 0; y < size; y++)
    for (int x = 0; x < size; x++)
    for (int channel = 0; channel < 4; channel++)
    {
        int sum = 0;
        for (int j = 0; j < samples; j++)
        for (int i = 0; i < samples; i++)
            sum += src[(y * samples + j) * pixels.Stride + (x * samples + i) * 4 + channel];
        dst[y * output.Stride + x * 4 + channel] = (byte)((sum + samples * samples / 2) / (samples * samples));
    }
    Marshal.Copy(dst, 0, output.Scan0, dst.Length);
    bitmap.UnlockBits(output);
    hi.UnlockBits(pixels);
    return bitmap;
}

static void WriteIcon(string path, Dictionary<int, Bitmap> images)
{
    using var file = new BinaryWriter(File.Create(path));
    file.Write((ushort)0);
    file.Write((ushort)1);
    file.Write((ushort)images.Count);
    var offset = 6 + images.Count * 16;
    using var pngs = new MemoryStream();
    foreach (var (size, image) in images)
    {
        using var data = new MemoryStream();
        image.Save(data, ImageFormat.Png);
        file.Write((byte)(size % 256));
        file.Write((byte)(size % 256));
        file.Write((ushort)0);
        file.Write((ushort)1);
        file.Write((ushort)32);
        file.Write((int)data.Length);
        file.Write(offset + (int)pngs.Position);
        data.WriteTo(pngs);
    }
    pngs.WriteTo(file.BaseStream);
}

static void Preview(string path, Dictionary<int, Bitmap> icons)
{
    using var output = new Bitmap(1000, 584);
    using var g = Graphics.FromImage(output);
    using var font = new Font("Segoe UI", 13, GraphicsUnit.Pixel);
    using var center = new StringFormat { Alignment = StringAlignment.Center };
    for (int row = 0; row < 2; row++)
    {
        int y = row * 292;
        using var bg = new SolidBrush(RGB(row == 0 ? 0xF1F5FA : 0x20232A));
        g.FillRectangle(bg, 0, y, output.Width, 292);
        Brush fg = row == 0 ? Brushes.DarkSlateGray : Brushes.Gainsboro;
        g.DrawImageUnscaled(icons[256], 24, y + 18);
        int x = 330;
        foreach (int size in new[] { 16, 20, 24, 28, 32, 40, 48, 64 })
        {
            g.DrawImageUnscaled(icons[size], x - size / 2, y + 70 - size / 2);
            g.DrawString(size.ToString(), font, fg, x, y + 109, center);
            x += 84;
        }
        g.DrawImageUnscaled(icons[80], 304, y + 162);
        g.DrawImageUnscaled(icons[96], 408, y + 154);
        g.DrawImageUnscaled(icons[128], 530, y + 138);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(icons[80], 740, y + 171, 20, 20);
        g.DrawString("FluentSnap", font, fg, 768, y + 172);
        g.DrawImage(icons[32], 742, y + 215, 16, 16);
        g.DrawString("Tray  32 → 16", font, fg, 768, y + 214);
    }
    output.Save(path, ImageFormat.Png);
}
