using PointF = System.Drawing.PointF;
using Graphics = System.Drawing.Graphics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using FluentSnap.Editing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Microsoft.UI.Xaml.Media.Imaging;
using Bitmap = System.Drawing.Bitmap;

using Rectangle = System.Drawing.Rectangle;

namespace FluentSnap.Controls;

public sealed partial class Editor : UserControl
{
    private readonly List<Mark> _marks = [];
    private readonly Stack<Mark> _redo = [];
    private readonly List<PointF> _points = [];
    private readonly CopyGesture _copy = new();
    private Mark[]? _redoBeforeTap;
    private MarkTool _tool = MarkTool.Arrow;
    private PointF _textOrigin;
    private uint? _pointer;
    private float _stroke;
    private Bitmap? _original;
    private int _cornerRadius;
    private Bitmap? _preview;
    private WriteableBitmap? _display;
    private byte[] _pixels = [];

    internal bool HasImage => _original != null;
    internal string Dimensions { get; private set; } = "";
    internal bool Typing => TextInput.Visibility == Visibility.Visible;
    internal event Action? DismissRequested;
    internal event Action? CopyRequested;
    internal event Action? OcrRequested;
    internal bool IsTall => _original != null && (long)_original.Height * 2 > (long)_original.Width * 3;
    internal bool HasMarks => _marks.Count > 0;
    internal event Action? Changed;

    public Editor()
    {
        InitializeComponent();
        SetupToolbar();
        TextInput.AddHandler(PointerPressedEvent, new PointerEventHandler(TextPressed), true);
    }

    // Ownership transfers to the editor until the next image or window close.
    internal void LoadImage(Bitmap bitmap, Mark[]? marks, int cornerRadius)
    {
        Clear();
        _original = bitmap;
        _cornerRadius = cornerRadius;
        if (marks != null) _marks.AddRange(marks);
        Dimensions = $"{bitmap.Width} × {bitmap.Height} px";
        Visibility = Visibility.Visible;
        PreviewScroll.ChangeView(null, 0, null, true);
        Fit();
    }

    internal void Clear()
    {
        _copy.Reset();
        _redoBeforeTap = null;
        TextInput.Visibility = Visibility.Collapsed;
        _pointer = null;
        _marks.Clear();
        _redo.Clear();
        Picture.Source = null;
        _display = null;
        _preview?.Dispose();
        _preview = null;
        _original?.Dispose();
        _original = null;
        _pixels = [];
    }

    internal Bitmap Export()
    {
        CommitText();
        return MarkRenderer.Render(_original!, _marks, _cornerRadius);
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => DismissRequested?.Invoke();
    private void Ocr_Click(object sender, RoutedEventArgs e) => OcrRequested?.Invoke();

    private void LayoutChanged(object sender, SizeChangedEventArgs e) => Fit();

    private void Fit()
    {
        if (_original == null || PreviewScroll.ActualWidth < 1 || PreviewScroll.ActualHeight < 1) return;
        var scale = Math.Min(2, Math.Max(1, PreviewScroll.ActualWidth - (IsTall ? 16 : 0)) / _original.Width);
        if (!IsTall) scale = Math.Min(scale, PreviewScroll.ActualHeight / _original.Height);
        Picture.Width = _original.Width * scale;
        Picture.Height = _original.Height * scale;
        Viewport.Height = Math.Max(PreviewScroll.ActualHeight, Picture.Height);

        // Only the on-screen surface is resized. Every point stays in original pixels.
        double maximumSide = IsTall ? 8192 : 2048;
        double previewLimit = Math.Min(maximumSide / Math.Max(_original.Width, _original.Height),
            Math.Sqrt(6_000_000d / _original.Width / _original.Height));
        double factor = Math.Min(scale * XamlRoot.RasterizationScale, Math.Min(1, previewLimit));
        int w = Math.Max(1, (int)Math.Round(_original.Width * factor));
        int h = Math.Max(1, (int)Math.Round(_original.Height * factor));
        _preview?.Dispose();
        _preview = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        _display = new WriteableBitmap(w, h);
        Picture.Source = _display;
        _pixels = new byte[w * h * 4];
        Paint();
    }

    private void Paint(Mark? pending = null)
    {
        if (_preview == null || _original == null || _display == null) return;
        using (var g = Graphics.FromImage(_preview))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.ScaleTransform((float)_preview.Width / _original.Width, (float)_preview.Height / _original.Height);
            MarkRenderer.DrawPreview(g, _original, pending == null ? _marks : _marks.Append(pending));
        }
        var data = _preview.LockBits(new Rectangle(0, 0, _preview.Width, _preview.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try { Marshal.Copy(data.Scan0, _pixels, 0, _pixels.Length); }
        finally { _preview.UnlockBits(data); }
        using (var stream = _display.PixelBuffer.AsStream()) stream.Write(_pixels);
        _display.Invalidate();
        UndoButton.IsEnabled = _marks.Count > 0;
        RedoButton.IsEnabled = _redo.Count > 0;
        UndoButton.Opacity = UndoButton.IsEnabled ? 1 : 0.32;
        RedoButton.Opacity = RedoButton.IsEnabled ? 1 : 0.32;
    }

    private PointF ToPixel(PointerRoutedEventArgs e)
    {
        var pos = e.GetCurrentPoint(Picture).Position;
        return new PointF((float)(Math.Clamp(pos.X / Picture.Width, 0, 1) * _original!.Width),
                          (float)(Math.Clamp(pos.Y / Picture.Height, 0, 1) * _original.Height));
    }

    private System.Drawing.Point PhysicalPoint(PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(this).Position;
        double scale = XamlRoot.RasterizationScale;
        return new((int)Math.Round(p.X * scale), (int)Math.Round(p.Y * scale));
    }

    private bool DoubleClick(PointerRoutedEventArgs e)
    {
        var previousRedo = _redoBeforeTap;
        _redoBeforeTap = null;
        if (!_copy.Press(PhysicalPoint(e), out var tap)) return false;
        if (tap != null && _marks.Count > 0 && ReferenceEquals(_marks[^1], tap))
        {
            _marks.RemoveAt(_marks.Count - 1);
            if (previousRedo != null)
                for (int i = previousRedo.Length - 1; i >= 0; i--) _redo.Push(previousRedo[i]);
            Paint();
            Changed?.Invoke();
        }
        e.Handled = true;
        CopyRequested?.Invoke();
        return true;
    }

    private void TextPressed(object sender, PointerRoutedEventArgs e)
    {
        // The first click in text mode puts the input box under the pointer.
        // Once the user is typing, all selection gestures belong to the text box.
        if (Typing && TextInput.Text.Length == 0 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            DoubleClick(e);
        _copy.Reset();
    }

    private void BeginMark(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != null || _original == null || !e.GetCurrentPoint(Picture).Properties.IsLeftButtonPressed) return;
        if (DoubleClick(e)) return;
        CommitText();
        _stroke = (float)Math.Clamp(StrokeSlider.Value * _original.Width / Picture.Width, 1, 64);
        if (_tool == MarkTool.Text)
        {
            var pos = e.GetCurrentPoint(Viewport).Position;
            _textOrigin = ToPixel(e);
            TextInput.Width = Math.Min(280, Viewport.ActualWidth);
            TextInput.FontSize = Math.Clamp(StrokeSlider.Value * 6, 12, 42);
            Canvas.SetLeft(TextInput, Math.Clamp(pos.X - 6, 0, Viewport.ActualWidth - TextInput.Width));
            Canvas.SetTop(TextInput, Math.Clamp(pos.Y - 3, 0, Math.Max(0, Viewport.ActualHeight - 72)));
            TextInput.Text = "";
            TextInput.Visibility = Visibility.Visible;
            TextInput.Focus(FocusState.Programmatic);
            _copy.Release(PhysicalPoint(e));
            e.Handled = true;
            return;
        }
        if (!Picture.CapturePointer(e.Pointer)) return;
        _pointer = e.Pointer.PointerId;
        _points.Clear();
        _points.Add(ToPixel(e));
    }

    private void TextKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
        e.Handled = true;
        if (e.Key == VirtualKey.Escape) TextInput.Text = "";
        CommitText();
    }

    private void TextLostFocus(object sender, RoutedEventArgs e) => CommitText();

    internal void CommitText()
    {
        if (!Typing) return;
        var text = TextInput.Text.Trim();
        TextInput.Visibility = Visibility.Collapsed;
        if (text.Length == 0 || !HasImage) return;
        _copy.Reset();
        _marks.Add(new Mark(MarkTool.Text, SelectedColor, _stroke, [_textOrigin], text));
        _redo.Clear();
        Paint();
        Changed?.Invoke();
    }

    private Mark Draft(PointerRoutedEventArgs e)
    {
        var end = ToPixel(e);
        if (_tool != MarkTool.Pen && _points.Count == 2) _points.RemoveAt(1);
        if (end != _points[^1]) _points.Add(end);
        return new Mark(_tool, SelectedColor, _stroke, _points.ToArray());
    }

    private void UpdateMark(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        _copy.Move(PhysicalPoint(e));
        Paint(Draft(e));
    }

    private void EndMark(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        _pointer = null;
        Picture.ReleasePointerCapture(e.Pointer);
        var mark = Draft(e);
        var a = mark.Points[0];
        var b = mark.Points[^1];
        bool valid = _tool switch
        {
            MarkTool.Pen => true,
            MarkTool.Arrow => a != b,
            _ => a.X != b.X && a.Y != b.Y
        };
        _copy.Release(PhysicalPoint(e), valid ? mark : null);
        if (valid)
        {
            _marks.Add(mark);
            // A first pen tap is provisional until we can distinguish a double click.
            if (_copy.HasTentativeMark && _redo.Count > 0) _redoBeforeTap = _redo.ToArray();
            _redo.Clear();
            Changed?.Invoke();
        }
        Paint();
    }

    private void CancelMark(object sender, PointerRoutedEventArgs e)
    {
        if (_pointer != e.Pointer.PointerId) return;
        _pointer = null;
        _copy.Reset();
        Paint();
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => Undo();
    private void Redo_Click(object sender, RoutedEventArgs e) => Redo();

    internal void Undo()
    {
        _copy.Reset();
        if (_pointer != null || _marks.Count == 0) return;
        _redo.Push(_marks[^1]);
        _marks.RemoveAt(_marks.Count - 1);
        Paint();
        Changed?.Invoke();
    }

    internal void Redo()
    {
        _copy.Reset();
        if (_pointer != null || !_redo.TryPop(out var mark)) return;
        _marks.Add(mark);
        Paint();
        Changed?.Invoke();
    }
}
