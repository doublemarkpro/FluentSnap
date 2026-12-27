using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace FluentSnap.Pinning;

internal enum PinAction { None, Copy, More, Close, TopMost, Opacity }

// Hover controls are painted over the preview only. They never become part of the bitmap.
internal static class PinChrome
{
    // Composite the backdrop, image and controls before publishing any pixels.
    // A 30,000 px scroll capture or a zoomed image must not allocate a second
    // window-sized surface. Limit each temporary 32-bit buffer to about 8 MiB.
    internal const int BufferPixels = 2 * 1024 * 1024;

    internal static IEnumerable<Rectangle> Bands(Rectangle dirty)
    {
        if (dirty.Width <= 0 || dirty.Height <= 0) yield break;
        int rows = Math.Max(1, BufferPixels / dirty.Width);
        for (int y = dirty.Top; y < dirty.Bottom; y += rows)
            yield return new Rectangle(dirty.Left, y, dirty.Width, Math.Min(rows, dirty.Bottom - y));
    }

    internal static void Paint(Graphics target, Rectangle clip, Bitmap image, Size client, bool pinned,
        Rectangle bar, PinAction hovered, float scale, string? notice, int opacityPercent, int corner = 0)
    {
        foreach (var band in Bands(Rectangle.Intersect(clip, new Rectangle(Point.Empty, client))))
        {
            // Allocate translates client coordinates to the buffer's origin.
            using var buffer = BufferedGraphicsManager.Current.Allocate(target, band);
            Draw(buffer.Graphics, image, client, pinned, bar, hovered, scale, notice, opacityPercent, corner);
            buffer.Render();
        }
    }

    public static void Draw(Graphics g, Bitmap image, Size client, bool pinned, Rectangle bar,
        PinAction hovered, float scale, string? notice, int opacityPercent = 100, int corner = 0)
    {
        var content = new Rectangle(1, 1, client.Width - 2, client.Height - 2);
        if (content.Width < 1 || content.Height < 1) return;
        using var outline = new Pen(pinned ? Color.FromArgb(26, 119, 213) : Color.FromArgb(98, 113, 132));
        if (Image.IsAlphaPixelFormat(image.PixelFormat) || content.Size != image.Size)
            g.FillRectangle(Brushes.White, content);
        if (corner > 0)
        {
            // The window region clips the outside. Composite antialiased pixels
            // over the outline instead of leaving white wedges on dark windows.
            using var border = new SolidBrush(outline.Color);
            g.FillRectangle(border, 0, 0, corner, corner);
            g.FillRectangle(border, client.Width - corner, 0, corner, corner);
            g.FillRectangle(border, 0, client.Height - corner, corner, corner);
            g.FillRectangle(border, client.Width - corner, client.Height - corner, corner, corner);
        }
        if (content.Size == image.Size)
            g.DrawImageUnscaled(image, 1, 1);
        else
        {
            var state = g.Save();
            g.InterpolationMode = content.Width >= 2 * image.Width
                ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, content, 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
            g.Restore(state);
        }
        g.DrawRectangle(outline, 0, 0, client.Width - 1, client.Height - 1);
        DrawBar(g, bar, hovered, pinned, opacityPercent);
        notice ??= hovered switch
        {
            PinAction.TopMost => pinned ? "取消置顶  ·  T" : "窗口置顶  ·  T",
            PinAction.Opacity => "选择不透明度  ·  Ctrl + 滚轮",
            _ => null
        };
        if (notice != null) DrawNotice(g, client, scale, notice);
    }

    public static Rectangle Bar(Size client, float scale)
    {
        int button = (int)Math.Round(28 * scale);
        int inset = (int)Math.Round(7 * scale);
        if (client.Width < button + 2 * inset || client.Height < button + 2 * inset) return Rectangle.Empty;
        // Narrow pins keep the overflow menu. Leave enough image uncovered for dragging.
        int slots = client.Height < 2 * button + inset ? 1 : Math.Min(3, (client.Width - 2 * inset) / button);
        return new Rectangle(client.Width - inset - slots * button, inset, slots * button, button);
    }

    // Status controls stay beside the edit actions only when there is room for both groups.
    public static (Rectangle Pin, Rectangle Opacity) StatusButtons(Rectangle bar)
    {
        if (bar.IsEmpty || bar.Width < 3 * bar.Height) return default;
        int Units(int dip) => (int)Math.Round(dip * bar.Height / 28d);
        int right = bar.Left - Units(12);
        int space = right - bar.Top;
        if (space < Units(82)) return default;
        bool expanded = space >= Units(182);
        int pin = expanded ? Units(70) : bar.Height;
        int opacity = Units(expanded ? 112 : 54);
        return (new Rectangle(right - opacity - pin, bar.Top, pin, bar.Height),
                new Rectangle(right - opacity, bar.Top, opacity, bar.Height));
    }

    public static PinAction HitTest(Rectangle bar, Point point)
    {
        if (bar.Contains(point)) return FirstButton(bar) + (point.X - bar.X) / bar.Height;
        var (pin, opacity) = StatusButtons(bar);
        if (pin.Contains(point)) return PinAction.TopMost;
        return opacity.Contains(point) ? PinAction.Opacity : PinAction.None;
    }

    private static PinAction FirstButton(Rectangle bar) =>
        bar.Width == 3 * bar.Height ? PinAction.Copy : PinAction.More;

    private static void DrawStrip(Graphics g, float width)
    {
        var strip = new RectangleF(-2, -2, width + 4, 32);
        var radius = new SizeF(8, 8);
        using var shadow = new SolidBrush(Color.FromArgb(45, 17, 35, 58));
        g.FillRoundedRectangle(shadow, new RectangleF(-2, -1, strip.Width, 33), radius);
        using var background = new SolidBrush(Color.FromArgb(251, 250, 252, 255));
        using var outline = new Pen(Color.FromArgb(55, 43, 58, 78));
        g.FillRoundedRectangle(background, strip, radius);
        g.DrawRoundedRectangle(outline, strip, radius);
    }

    private static void DrawStatus(Graphics g, Rectangle pin, Rectangle opacity, PinAction hovered, bool pinned, int percent)
    {
        var state = g.Save();
        float scale = pin.Height / 28f;
        float divider = pin.Width / scale, width = (pin.Width + opacity.Width) / scale;
        bool expanded = pin.Width > pin.Height;
        g.TranslateTransform(pin.X, pin.Y);
        g.ScaleTransform(scale, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        DrawStrip(g, width);
        using var highlight = new SolidBrush(Color.FromArgb(220, 233, 251));
        using var selected = new SolidBrush(Color.FromArgb(234, 243, 255));
        if (pinned || hovered == PinAction.TopMost)
            g.FillRoundedRectangle(hovered == PinAction.TopMost ? highlight : selected,
                new RectangleF(1, 1, divider - 2, 26), new SizeF(6, 6));
        if (hovered == PinAction.Opacity)
            g.FillRoundedRectangle(highlight, new RectangleF(divider + 1, 1, width - divider - 2, 26), new SizeF(6, 6));

        using var ink = new SolidBrush(Color.FromArgb(31, 48, 70));
        using var pinInk = new SolidBrush(pinned ? Color.FromArgb(0, 95, 181) : ink.Color);
        using var pen = new Pen(pinInk, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var icon = g.Save();
        g.TranslateTransform(expanded ? 15 : 14, 14);
        if (!pinned) g.RotateTransform(35);
        PointF[] head = [new(-4.5f, -6), new(4.5f, -6), new(3, -4), new(3, 0), new(5.5f, 2), new(-5.5f, 2), new(-3, 0), new(-3, -4)];
        if (pinned) g.FillPolygon(pinInk, head);
        g.DrawPolygon(pen, head);
        g.DrawLine(pen, 0, 2, 0, 7);
        g.Restore(icon);
        using var font = new Font("Microsoft YaHei UI", 12, GraphicsUnit.Pixel);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                                              FormatFlags = StringFormatFlags.NoWrap };
        if (expanded)
            g.DrawString(pinned ? "已置顶" : "未置顶", font, pinInk, new RectangleF(20, 0, divider - 22, 28), format);
        string text = expanded ? $"不透明度 {percent}%" : $"{percent}%";
        g.DrawString(text, font, ink, new RectangleF(divider, 0, width - divider - 12, 28), format);
        pen.Color = ink.Color;
        g.DrawLines(pen, new PointF[] { new(width - 14, 12.5f), new(width - 10.5f, 16), new(width - 7, 12.5f) });
        g.Restore(state);
    }

    public static void DrawBar(Graphics g, Rectangle bar, PinAction hovered, bool pinned = true, int opacityPercent = 100)
    {
        if (bar.IsEmpty) return;
        var (pin, opacity) = StatusButtons(bar);
        if (!pin.IsEmpty) DrawStatus(g, pin, opacity, hovered, pinned, opacityPercent);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(bar.X, bar.Y);
        g.ScaleTransform(bar.Height / 28f, bar.Height / 28f);
        int slots = bar.Width / bar.Height;
        var first = FirstButton(bar);
        DrawStrip(g, slots * 28);
        if (hovered >= first && hovered < first + slots)
        {
            using var selection = new SolidBrush(hovered == PinAction.Close
                ? Color.FromArgb(197, 44, 58) : Color.FromArgb(220, 233, 251));
            g.FillRoundedRectangle(selection, new RectangleF(28 * (hovered - first) + 1, 1, 26, 26), new SizeF(6, 6));
        }

        var ink = Color.FromArgb(31, 48, 70);
        using var line = new Pen(ink, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (first == PinAction.Copy)
        {
            g.DrawRoundedRectangle(line, new RectangleF(11, 7, 10, 11), new SizeF(2, 2));
            g.DrawLines(line, new PointF[] { new(7, 11), new(7, 21), new(17, 21) });
        }
        else g.TranslateTransform(-28, 0);
        using var dots = new SolidBrush(ink);
        for (int x = 36; x <= 48; x += 6) g.FillEllipse(dots, x - 1.5f, 12.5f, 3, 3);
        if (slots > 1)
        {
            if (hovered == PinAction.Close) line.Color = Color.White;
            g.DrawLine(line, 65, 9, 75, 19);
            g.DrawLine(line, 75, 9, 65, 19);
        }
        g.Restore(state);
    }

    public static void DrawNotice(Graphics g, Size client, float scale, string notice)
    {
        using var font = new Font("Microsoft YaHei UI", 12.5f * scale, GraphicsUnit.Pixel);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var textSize = g.MeasureString(notice, font);
        float width = textSize.Width + 20 * scale, height = textSize.Height + 10 * scale;
        if (width + 6 * scale > client.Width || height + 45 * scale > client.Height) return;

        var pill = new RectangleF((client.Width - width) / 2f, client.Height - height - 8 * scale, width, height);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var fill = new SolidBrush(Color.FromArgb(227, 26, 37, 54));
        g.FillRoundedRectangle(fill, pill, new SizeF(7 * scale, 7 * scale));
        g.DrawString(notice, font, Brushes.White, pill.Left + 10 * scale, pill.Top + 5 * scale);
    }
}
