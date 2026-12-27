using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using FluentSnap.Editing;

namespace FluentSnap.Capture;

// Both painting and hit-testing use these exact client-pixel bounds.
internal sealed class SelectionToolbar
{
    internal sealed record Button(string Key, string Hint, RectangleF Bounds, int Index = -1);
    private static readonly (string Key, string Hint)[] Commands =
    [
        ("Move", "方向键移动 · Ctrl 调左上 · Shift 调右下"), ("Corners", "透明圆角  R"),
        ("Rectangle", "矩形"), ("Ellipse", "椭圆"),
        ("Arrow", "箭头"), ("Pen", "画笔"), ("Mosaic", "马赛克"), ("Cover", "纯色遮盖"), ("Text", "文字"),
        ("Undo", "撤销  Ctrl+Z"), ("Redo", "重做  Ctrl+Y"),
        ("Ocr", "提取文字  Ctrl+T"), ("Scroll", "滚动长截图  Ctrl+L"),
        ("Pin", "贴图  选区内按中键 / 空格 / Ctrl+P"), ("Save", "另存为  Ctrl+S"), ("Edit", "在编辑器中打开"),
        ("Cancel", "取消  Esc"), ("Done", "双击选区或按 Enter 复制")
    ];

    private static readonly Color Blue = Color.FromArgb(0, 103, 192);
    private static readonly Color Dark = Color.FromArgb(32, 41, 54);
    private static readonly Color Border = Color.FromArgb(212, 219, 229);
    private readonly List<Button> _buttons = [];
    private readonly List<PointF> _dividers = [];
    private readonly Rectangle _monitor;
    private readonly float _unit;
    private readonly bool _compact;
    internal RectangleF Main { get; }
    internal RectangleF Options { get; }
    internal IReadOnlyList<Button> Buttons => _buttons;
    private const int ButtonSize = 34, DoneSize = 72, Separator = 9, Pad = 6, Height = ButtonSize + Pad * 2;
    private const int Gap = 7, OptionSize = 30;

    public SelectionToolbar(SelectionSession session, Rectangle monitor)
    {
        _monitor = monitor;
        var area = session.Area;
        _compact = monitor.Width < 780 * session.Scale;
        int WidthOf(string key) => key switch
        {
            "Done" => DoneSize, "Ocr" when !_compact => 92, "Scroll" when !_compact => 80, _ => ButtonSize
        };
        var width = Commands.Sum(c => WidthOf(c.Key)) + Pad * 2 + 4 * Separator;
        _unit = Math.Min(session.Scale, Math.Min((float)monitor.Width / (width + 2 * Gap),
            (float)monitor.Height / (Height * 2 + Gap * 3)));
        float u = _unit, gap = Gap * u, h = Height * u, w = width * u;
        float LimitX(float target, float size) =>
            Math.Clamp(target, monitor.Left + gap, Math.Max(monitor.Left + gap, monitor.Right - gap - size));
        float left = LimitX(area.Right - w, w);
        float above = area.Top - monitor.Top, below = monitor.Bottom - area.Bottom;
        // Reserve space for both rows up front so changing tools never moves the main row.
        float required = (Height * 2 + Gap * 3) * u;
        bool down = below >= required || (above < required && below >= above);
        float top = down ? Math.Min(area.Bottom + gap, monitor.Bottom - required + gap)
                         : Math.Max(area.Top - gap - h, monitor.Top + gap * 2 + h);
        Main = new RectangleF(left, top, w, h);
        float x = left + Pad * u;
        foreach (var (key, hint) in Commands)
        {
            if (key is "Undo" or "Ocr" or "Pin" or "Cancel")
            {
                _dividers.Add(new(x + Separator * u / 2, top + h / 2));
                x += Separator * u;
            }
            float cellWidth = WidthOf(key) * u;
            var tip = key switch
            {
                "Scroll" when !CanScroll(area) => "请框选较大的可滚动内容区域",
                "Corners" when !session.CanRound => "选区过小，无法使用圆角",
                "Corners" when session.CornerRadius > 0 => "恢复直角  R",
                _ => hint
            };
            _buttons.Add(new(key, tip, new(x, top + Pad * u, cellWidth, ButtonSize * u)));
            x += cellWidth;
        }

        if (session.Tool is not { } tool) return;
        bool sizes = tool != MarkTool.Cover, colors = tool != MarkTool.Mosaic;
        int count = (sizes ? 3 : 0) + (colors ? MarkStyle.Colors.Length : 0);
        float optionWidth = (Pad * 2 + OptionSize * count + (sizes && colors ? Separator : 0)) * u;
        float center = _buttons.First(b => b.Key == tool.ToString()).Bounds.Left + ButtonSize * u / 2;
        float optionY = down ? Main.Bottom + gap : Main.Top - h - gap;
        float optionX = Math.Clamp(center - optionWidth / 2, Main.Left, Main.Right - optionWidth);
        Options = new RectangleF(optionX, optionY, optionWidth, h);
        x = Options.Left + Pad * u;
        void AddOption(string key, string label, int index)
        {
            _buttons.Add(new(key, label, new RectangleF(x, optionY + 8 * u, OptionSize * u, OptionSize * u), index));
            x += OptionSize * u;
        }
        if (sizes)
        {
            AddOption("Width", "细", 0);
            AddOption("Width", "中", 1);
            AddOption("Width", "粗", 2);
        }
        if (colors && sizes)
        {
            _dividers.Add(new(x + Separator * u / 2, optionY + h / 2));
            x += Separator * u;
        }
        if (colors)
            for (int i = 0; i < MarkStyle.Colors.Length; i++)
                AddOption("Color", MarkStyle.Names[i], i);
    }

    internal bool Contains(Point p) => Main.Contains(p) || Options.Contains(p);
    internal Button? Hit(Point p) => _buttons.Find(b => b.Bounds.Contains(p));

    internal (string Text, RectangleF Box) SelectionHint(Graphics g, Font font, SelectionSession session, bool editing)
    {
        var r = session.Area;
        float scale = session.Scale;
        string dimensions = $"{r.Width} × {r.Height} px";
        const string shortcuts = "双击复制 · 中键 / 空格贴图";
        string text = editing ? dimensions : $"{dimensions}   ·   {shortcuts}";
        var size = g.MeasureString(text, font);
        if (!editing && size.Width + 16 * scale > _monitor.Width)
        {
            text = $"{dimensions}\n{shortcuts}";
            size = g.MeasureString(text, font);
            if (size.Width + 16 * scale > _monitor.Width)
            {
                text = dimensions;
                size = g.MeasureString(text, font);
            }
        }
        float width = size.Width + 16 * scale, height = size.Height + 10 * scale;
        if (width > _monitor.Width || height > _monitor.Height) return default;

        // If the bar is on the same side, leave room for its hover tooltip too.
        var bar = Options.IsEmpty ? Main : RectangleF.Union(Main, Options);
        float x = Math.Clamp(r.Left, _monitor.Left, _monitor.Right - width);
        float above = Math.Min(r.Top - 9 * scale, bar.Top - 42 * _unit) - height;
        float below = Math.Max(r.Bottom + 9 * scale, bar.Bottom + 42 * _unit);
        if (above >= _monitor.Top) return (text, new(x, above, width, height));
        if (below + height <= _monitor.Bottom) return (text, new(x, below, width, height));

        // A full-screen selection has no outside margin. Use the edge furthest from the bar.
        x = _monitor.Left + (_monitor.Width - width) / 2;
        float y = bar.Top - _monitor.Top > _monitor.Bottom - bar.Bottom
            ? _monitor.Top + 12 * scale : _monitor.Bottom - 12 * scale - height;
        var box = new RectangleF(x, y, width, height);
        return ((RectangleF)_monitor).Contains(box) && !bar.IntersectsWith(box) ? (text, box) : default;
    }

    internal static bool CanScroll(Rectangle r) => ScrollStitcher.Supports(r.Size);

    internal static bool Enabled(Button b, SelectionSession s) =>
        b.Key switch { "Undo" => s.CanUndo, "Redo" => s.CanRedo, "Scroll" => CanScroll(s.Area),
            "Corners" => s.CanRound, _ => true };

    internal static void Apply(Button button, SelectionSession s)
    {
        switch (button.Key)
        {
            case "Undo": s.Undo(); break;
            case "Redo": s.Redo(); break;
            case "Move": s.Tool = null; break;
            case "Corners": s.ToggleCorners(); break;
            case "Color": s.ColorIndex = button.Index; break;
            case "Width": s.WidthIndex = button.Index; break;
            default:
                if (Enum.TryParse<MarkTool>(button.Key, out var tool))
                    s.Tool = s.Tool == tool ? null : tool;
                break;
        }
    }

    public void Draw(Graphics g, SelectionSession s, Button? hover, bool hint)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        DrawPanel(g, Main);
        if (!Options.IsEmpty) DrawPanel(g, Options);
        using var line = new Pen(Border, _unit);
        foreach (var p in _dividers)
            g.DrawLine(line, p.X, p.Y - 9 * _unit, p.X, p.Y + 9 * _unit);
        foreach (var button in _buttons) DrawButton(g, s, button, button == hover);
        if (hint && hover != null) DrawHint(g, hover);
        g.Restore(state);
    }

    private void DrawPanel(Graphics g, RectangleF panel)
    {
        var radius = new SizeF(10 * _unit, 10 * _unit);
        using var border = new Pen(Border, _unit);
        var shadow = panel;
        shadow.Offset(0, 2 * _unit);
        using var blur = new SolidBrush(Color.FromArgb(13, 10, 29, 51));
        for (int i = 1; i <= 5; i++)
            g.FillRoundedRectangle(blur, RectangleF.Inflate(shadow, i * _unit, i * _unit), radius);
        g.FillRoundedRectangle(Brushes.White, panel, radius);
        g.DrawRoundedRectangle(border, panel, radius);
    }

    private void DrawButton(Graphics g, SelectionSession s, Button button, bool hover)
    {
        float u = _unit;
        var r = button.Bounds;
        float x = r.Left + r.Width / 2, y = r.Top + r.Height / 2;
        var key = button.Key;
        bool enabled = Enabled(button, s);
        bool active = key == (s.Tool?.ToString() ?? "Move") || (key == "Width" && button.Index == s.WidthIndex)
            || (key == "Corners" && s.CornerRadius > 0);
        var ink = !enabled ? Color.FromArgb(169, 178, 192) : active ? Blue : Dark;
        if (hover && key == "Cancel") ink = Color.Firebrick;
        if (key == "Done" || active || (hover && enabled))
        {
            Color background = key switch
            {
                "Done" => hover ? Color.FromArgb(0, 89, 169) : Blue,
                "Cancel" => Color.MistyRose,
                _ => active ? Color.FromArgb(220, 237, 255) : Color.FromArgb(238, 242, 248)
            };
            using var fill = new SolidBrush(background);
            g.FillRoundedRectangle(fill, RectangleF.Inflate(r, -u, -u), new SizeF(6 * u, 6 * u));
        }
        if (key == "Width")
        {
            float radius = (2 + button.Index * 1.5f) * u;
            using var dot = new SolidBrush(ink);
            g.FillEllipse(dot, x - radius, y - radius, radius * 2, radius * 2);
        }
        else if (key == "Color")
        {
            var color = MarkStyle.Colors[button.Index];
            using var swatch = new SolidBrush(color);
            g.FillEllipse(swatch, x - 9 * u, y - 9 * u, 18 * u, 18 * u);
            using var edge = new Pen(Color.FromArgb(45, Dark), u);
            g.DrawEllipse(edge, x - 9 * u, y - 9 * u, 18 * u, 18 * u);
            if (button.Index != s.ColorIndex) return;
            using var ring = new Pen(Blue, 1.8f * u);
            g.DrawEllipse(ring, x - 12.5f * u, y - 12.5f * u, 25 * u, 25 * u);
            ToolIcons.Draw(g, "Done", new RectangleF(x - 7 * u, y - 7 * u, 14 * u, 14 * u),
                color.R > 225 && color.G > 155 ? Dark : Color.White);
        }
        else if (!_compact && key is "Ocr" or "Scroll")
        {
            ToolIcons.Draw(g, key, new RectangleF(r.Left + 6 * u, y - 10 * u, 20 * u, 20 * u), ink);
            using var font = new Font("Microsoft YaHei UI", 13 * u, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(ink);
            using var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center };
            g.DrawString(key == "Ocr" ? "提取文字" : "长截图", font, brush, new PointF(r.Left + 30 * u, y), format);
        }
        else if (key == "Done")
        {
            ToolIcons.Draw(g, key, new RectangleF(r.Left + 9 * u, y - 9 * u, 18 * u, 18 * u), Color.White);
            using var font = new Font("Microsoft YaHei UI", 14 * u, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("复制", font, Brushes.White, new PointF(r.Left + 46 * u, y), format);
        }
        else ToolIcons.Draw(g, key, new RectangleF(x - 10 * u, y - 10 * u, 20 * u, 20 * u), ink);
    }

    private void DrawHint(Graphics g, Button button)
    {
        float u = _unit;
        using var font = new Font("Microsoft YaHei UI", 12 * u, GraphicsUnit.Pixel);
        float width = g.MeasureString(button.Hint, font).Width + 14 * u;
        var panel = Main.Contains(button.Bounds) ? Main : Options;
        float x = Math.Clamp(button.Bounds.Left + button.Bounds.Width / 2 - width / 2,
            _monitor.Left + 4 * u, _monitor.Right - width - 4 * u);
        float y = panel.Top - 36 * u;
        if (!Options.IsEmpty && ((panel == Main && Options.Top < Main.Top) ||
            (panel == Options && Options.Top > Main.Top))) y = panel.Bottom + 7 * u;
        if (y < _monitor.Top) y = Math.Max(Main.Bottom, Options.Bottom) + 7 * u;
        if (y + 29 * u > _monitor.Bottom)
            y = (Options.IsEmpty ? Main.Top : Math.Min(Main.Top, Options.Top)) - 36 * u;
        using var background = new SolidBrush(Color.FromArgb(244, Dark));
        g.FillRoundedRectangle(background, new RectangleF(x, y, width, 29 * u), new SizeF(5 * u, 5 * u));
        g.DrawString(button.Hint, font, Brushes.White, x + 7 * u, y + 5 * u);
    }
}
