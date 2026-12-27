using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using FluentSnap.Editing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Color = System.Drawing.Color;

namespace FluentSnap.Controls;

public sealed partial class Editor
{
    private readonly Dictionary<MarkTool, Button> _tools = [];
    private readonly List<(Ellipse Ring, Image Check)> _swatches = [];
    private int _colorIndex;
    private Color SelectedColor => MarkStyle.Colors[_colorIndex];
    private bool Dark => ActualTheme == ElementTheme.Dark;
    private Color Ink => Dark ? Color.WhiteSmoke : Color.FromArgb(37, 47, 61);
    private Color Accent => Dark ? Color.FromArgb(113, 193, 255) : Color.FromArgb(0, 95, 184);

    private static SolidColorBrush Brush(Color color) =>
        new(Windows.UI.Color.FromArgb(color.A, color.R, color.G, color.B));

    // Rasterize at 3x and downsample at the monitor's actual DPI. Never depend on icon font fallback.
    internal static Image Icon(string name, Color color, int size = 20)
    {
        int side = size * 3;
        using var bmp = new System.Drawing.Bitmap(side, side, PixelFormat.Format32bppPArgb);
        using (var g = System.Drawing.Graphics.FromImage(bmp))
            ToolIcons.Draw(g, name, new(0, 0, side, side), color);
        var output = new WriteableBitmap(side, side);
        var bytes = new byte[side * side * 4];
        var data = bmp.LockBits(new(0, 0, side, side), ImageLockMode.ReadOnly, bmp.PixelFormat);
        try { Marshal.Copy(data.Scan0, bytes, 0, bytes.Length); }
        finally { bmp.UnlockBits(data); }
        using (var stream = output.PixelBuffer.AsStream()) stream.Write(bytes);
        return new Image { Source = output, Width = size, Height = size, IsHitTestVisible = false };
    }

    private static Button ToolbarButton(string name, int size, string id)
    {
        var button = new Button
        {
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Padding = new Thickness(0), BorderThickness = new Thickness(0),
            Height = size, Width = size, MinWidth = 0, MinHeight = 0, CornerRadius = new CornerRadius(7)
        };
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetAutomationId(button, id);
        ToolTipService.SetToolTip(button, name);
        return button;
    }

    private void SetupToolbar()
    {
        (MarkTool Tool, string Name)[] choices =
        [
            (MarkTool.Rectangle, "矩形"), (MarkTool.Ellipse, "椭圆"), (MarkTool.Arrow, "箭头"),
            (MarkTool.Pen, "画笔"), (MarkTool.Mosaic, "马赛克"), (MarkTool.Cover, "纯色遮盖"), (MarkTool.Text, "文字")
        ];
        foreach (var (tool, label) in choices)
        {
            var button = ToolbarButton(label, 34, tool.ToString());
            button.Click += (_, _) => SelectTool(tool);
            _tools.Add(tool, button);
            Tools.Children.Add(button);
        }
        for (int i = 0; i < MarkStyle.Colors.Length; ++i)
        {
            int index = i;
            var color = MarkStyle.Colors[i];
            var button = ToolbarButton(MarkStyle.Names[i], 30, $"Color{i}");
            button.CornerRadius = new CornerRadius(15);
            var ring = new Ellipse { Width = 26, Height = 26, StrokeThickness = 2 };
            var fill = new Ellipse
            {
                Width = 18, Height = 18, Fill = Brush(color),
                Stroke = Brush(Color.FromArgb(48, 96, 105, 117)), StrokeThickness = 1
            };
            var check = Icon("Done", i is 1 or 6 ? Color.Black : Color.White, 13);
            var grid = new Grid { Width = 28, Height = 28, IsHitTestVisible = false };
            grid.Children.Add(ring);
            grid.Children.Add(fill);
            grid.Children.Add(check);
            _swatches.Add((ring, check));
            button.Content = grid;
            button.Click += (_, _) => SelectColor(index);
            Palette.Children.Add(button);
        }
        ActualThemeChanged += (_, _) => RefreshToolbar();
        RefreshToolbar();
    }

    private void RefreshToolbar()
    {
        UndoButton.Content = Icon("Undo", Ink);
        RedoButton.Content = Icon("Redo", Ink);
        Dismiss.Content = Icon("Cancel", Ink, 18);
        OcrButton.Content = Icon("Ocr", Ink);
        foreach (var (tool, button) in _tools) button.Content = Icon(tool.ToString(), Ink);
        SelectTool(_tool);
        SelectColor(_colorIndex);
    }

    private void SelectTool(MarkTool tool)
    {
        _copy.Reset();
        var from = _tools[_tool];
        from.Content = Icon(_tool.ToString(), Ink);
        from.Background = Brush(Color.Transparent);
        AutomationProperties.SetItemStatus(from, "");
        _tool = tool;
        var next = _tools[tool];
        next.Content = Icon(tool.ToString(), Accent);
        next.Background = Brush(Color.FromArgb(Dark ? 48 : 29, Accent));
        AutomationProperties.SetItemStatus(next, "已选中");
        WeightButton.IsEnabled = tool != MarkTool.Cover;
        Palette.Opacity = tool == MarkTool.Mosaic ? 0.45 : 1;
        Palette.IsHitTestVisible = tool != MarkTool.Mosaic;
    }

    private void SelectColor(int index)
    {
        _copy.Reset();
        _colorIndex = index;
        for (int i = 0; i < _swatches.Count; i++)
        {
            var (ring, check) = _swatches[i];
            ring.Stroke = Brush(Accent);
            check.Visibility = ring.Visibility = index == i ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(Palette.Children[i], index == i ? "已选中" : "");
        }
    }

    private void StrokeChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (WeightDot != null) WeightDot.Width = WeightDot.Height = 2 + 2 * e.NewValue;
    }
}
