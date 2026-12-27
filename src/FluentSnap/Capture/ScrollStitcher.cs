using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FluentSnap.Capture;

internal enum ScrollStep { Added, Unchanged, NoMatch, Limit }

// The output is a sequence of non-overlapping strips plus the tail of the
// latest viewport. A single preceding viewport is retained for undo.
internal sealed class ScrollStitcher : IDisposable
{
    internal const int MinWidth = 24, MinHeight = 48, MaxHeight = 30_000, MaxPixels = 40_000_000;
    private readonly List<Bitmap?> _strips = [];
    private readonly int _columns;
    private Bitmap _last;
    private Bitmap? _previous;
    private readonly int[] _row;
    private int[] _samples, _incoming;
    private int[]? _undone;
    private int _skip, _previousSkip, _previousHeight;
    private bool _disposed;

    public int Height { get; private set; }
    public int Count => _strips.Count + 1;
    public bool CanUndo => _previous != null;
    public bool WaitingAfterUndo => _undone != null;

    internal static bool Supports(Size size) =>
        size.Width is >= MinWidth and <= MaxHeight && size.Height is >= MinHeight and <= MaxHeight &&
        (long)size.Width * size.Height <= MaxPixels;

    public ScrollStitcher(Bitmap initial)
    {
        if (!Supports(initial.Size))
            throw new ArgumentOutOfRangeException(nameof(initial), "选区至少为 24 × 48 像素，最长边 30000 像素，总像素不超过 4000 万。");
        Height = initial.Height;
        _columns = Math.Min(192, initial.Width);
        _row = new int[initial.Width];
        _samples = new int[_columns * Height];
        _incoming = new int[_samples.Length];
        Sample(initial, _samples);
        _last = Copy(initial, 0, Height);
    }

    private static Bitmap Copy(Bitmap frame, int top, int height) =>
        frame.Clone(new Rectangle(0, top, frame.Width, height), PixelFormat.Format32bppArgb);

    public ScrollStep Add(Bitmap frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (frame.Size != _last.Size) return ScrollStep.NoMatch;
        Sample(frame, _incoming);
        // A tooltip, cursor highlight or blinking caret may change while the
        // document is still on the discarded page. Wait for actual movement.
        if (_undone != null)
        {
            if (MostlyStationary(_undone, _incoming)) return ScrollStep.Unchanged;
            _undone = null;
        }
        var step = Match(_incoming, out int shift, out int cut);
        if (step != ScrollStep.Added) return step;
        if (Height + shift > Math.Min(MaxHeight, MaxPixels / frame.Width)) return ScrollStep.Limit;

        // Split inside the matched moving content. The initial header and
        // final footer appear exactly once, even when their heights are unknown.
        cut = Math.Max(_skip, cut);
        var next = Copy(frame, 0, frame.Height);
        try { _strips.Add(cut > _skip ? Copy(_last, _skip, cut - _skip) : null); }
        catch { next.Dispose(); throw; }
        _previous?.Dispose();
        (_previous, _previousSkip, _previousHeight) = (_last, _skip, Height);
        (_last, _skip) = (next, cut - shift);
        (_samples, _incoming) = (_incoming, _samples);
        Height += shift;
        return ScrollStep.Added;
    }

    public bool Undo()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_previous == null) return false;
        _undone = _samples;
        _samples = new int[_incoming.Length];
        Sample(_previous, _samples);
        _last.Dispose();
        _strips[^1]?.Dispose();
        _strips.RemoveAt(_strips.Count - 1);
        (_last, _skip, Height) = (_previous, _previousSkip, _previousHeight);
        _previous = null;
        return true;
    }

    public Bitmap Render()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Compose(new Size(_last.Width, Height));
    }

    public Bitmap Preview(Size bounds)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (bounds.Width <= 0 || bounds.Height <= 0) throw new ArgumentOutOfRangeException(nameof(bounds));
        double factor = Math.Min(1, Math.Min((double)bounds.Width / _last.Width, (double)bounds.Height / Height));
        return Compose(new Size(Math.Max(1, (int)Math.Round(_last.Width * factor)), Math.Max(1, (int)Math.Round(Height * factor))));
    }

    private Bitmap Compose(Size size)
    {
        var output = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(output);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.InterpolationMode = size.Height == Height ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            int rows = 0, top = 0;
            void Draw(Bitmap strip, int skip)
            {
                rows += strip.Height - skip;
                // Round cumulative boundaries, not individual scaled heights.
                int bottom = (int)Math.Round(rows * (double)size.Height / Height);
                // Passing ImageAttributes can change low-order color bits even
                // with 1:1 sampling. Reserve the filtered path for thumbnails.
                if (size.Height == Height)
                    g.DrawImage(strip, new Rectangle(0, top, size.Width, bottom - top),
                        0, skip, strip.Width, strip.Height - skip, GraphicsUnit.Pixel);
                else if (bottom > top)
                    g.DrawImage(strip, new Rectangle(0, top, size.Width, bottom - top),
                        0, skip, strip.Width, strip.Height - skip, GraphicsUnit.Pixel, attributes);
                top = bottom;
            }
            foreach (var strip in _strips)
                if (strip != null) Draw(strip, 0);
            Draw(_last, _skip);
            return output;
        }
        catch { output.Dispose(); throw; }
    }

    // Keep every vertical position for exact one-pixel alignment. Only the
    // horizontal axis is sampled. Inset slightly to avoid browser scrollbars.
    private void Sample(Bitmap source, int[] samples)
    {
        int w = source.Width, h = source.Height;
        int inset = Math.Min(16, Math.Min((w - _columns) / 2, w / 40));
        var format = source.PixelFormat == PixelFormat.Format32bppRgb
            ? PixelFormat.Format32bppRgb : PixelFormat.Format32bppArgb;
        var data = source.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, format);
        try
        {
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, _row, 0, w);
                for (int x = 0; x < _columns; x++)
                    samples[y * _columns + x] = _row[inset + (2 * x + 1) * (w - 2 * inset) / (2 * _columns)];
            }
        }
        finally { source.UnlockBits(data); }
    }

    private static int Difference(int a, int b)
    {
        if (a == b) return 0;
        int r = Math.Abs((a >> 16 & 255) - (b >> 16 & 255));
        int g = Math.Abs((a >> 8 & 255) - (b >> 8 & 255));
        return Math.Max(Math.Max(r, g), Math.Abs((a & 255) - (b & 255)));
    }

    private readonly record struct Candidate(int Shift, double Error, int Cut = 0);

    private bool MostlyStationary(int[] a, int[] b)
    {
        int changed = 0, changedRows = 0;
        for (int row = 0; row < a.Length; row += _columns)
        {
            int hits = 0;
            for (int i = row; i < row + _columns; i++)
                if (Difference(a[i], b[i]) > 10) hits++;
            changed += hits;
            if (hits > 1) changedRows++;
            if (changed > a.Length / 40 || changedRows > _last.Height / 3) return false;
        }
        return true;
    }

    private ScrollStep Match(int[] next, out int shift, out int cut)
    {
        shift = cut = 0;
        int n = _columns, h = _last.Height;
        if (next.AsSpan().SequenceEqual(_samples)) return ScrollStep.Unchanged;
        int first = 0, last = h - 1, changed = 0;
        var rowChanges = new byte[h];
        int[] old = _samples;
        // Ignore stationary chrome. A blank row matching itself does not
        // establish that the viewport moved.
        for (int y = 0; y < h; y++)
        {
            int hits = 0;
            for (int i = y * n; i < (y + 1) * n; i++)
                if (Difference(old[i], next[i]) > 10) hits++;
            changed += hits;
            rowChanges[y] = (byte)hits;
        }
        int threshold = Math.Clamp(changed / h / 4, 1, 6);
        while (first < h && rowChanges[first] < threshold) first++;
        while (last >= first && rowChanges[last] < threshold) last--;
        if (changed < 8 || last - first < 2) return ScrollStep.Unchanged;

        // Sample the changed pixels evenly, including sparse foreground text.
        Span<int> anchors = stackalloc int[640];
        int start = first * n, end = (last + 1) * n;
        int step = Math.Max(1, (changed + anchors.Length - 1) / anchors.Length);
        int seen = 0, count = 0;
        for (int i = start; i < end; i++)
            if (Difference(old[i], next[i]) > 10 && seen++ % step == 0) anchors[count++] = i;

        // Search in both directions; a stronger reverse match must veto a
        // plausible but incorrect forward match on a repeating list.
        Span<Candidate> shortlist = stackalloc Candidate[10];
        int used = 0;
        int limit = Math.Min(h * 4 / 5, last - first - 1);
        for (int dy = -limit; dy <= limit; dy++)
        {
            if (dy == 0) continue;
            int offset = dy * n, hits = 0, loss = 0;
            bool hasEdge = false;
            foreach (int p in anchors[..count])
            {
                if (p - offset >= start && p - offset < end)
                {
                    int error = Difference(old[p], next[p - offset]);
                    loss += Math.Min(40, error);
                    if (!hasEdge && error <= 8) hasEdge = Edge(old, p, next, p - offset);
                    hits++;
                }
                if (p + offset >= start && p + offset < end)
                {
                    int error = Difference(next[p], old[p + offset]);
                    loss += Math.Min(40, error);
                    if (!hasEdge && error <= 8) hasEdge = Edge(old, p + offset, next, p);
                    hits++;
                }
            }
            if (!hasEdge || hits < Math.Max(4, count / 16) || loss > hits * 13) continue;
            double mean = (double)loss / hits;
            int index = used;
            while (index > 0 && shortlist[index - 1].Error > mean) index--;
            if (index == shortlist.Length) continue;
            used = Math.Min(used + 1, shortlist.Length);
            for (int j = used - 1; j > index; j--) shortlist[j] = shortlist[j - 1];
            shortlist[index] = new(dy, mean);
        }

        var best = new Candidate(0, double.PositiveInfinity);
        double runnerUp = double.PositiveInfinity;
        foreach (var item in shortlist[..used])
        {
            var match = item.Shift > 0 ? Verify(old, next, first, last, item.Shift)
                                      : Verify(next, old, first, last, -item.Shift);
            if (match.Error >= best.Error)
                runnerUp = Math.Min(runnerUp, match.Error);
            else
            {
                runnerUp = best.Error;
                best = match with { Shift = item.Shift };
            }
        }
        if (best.Shift <= 0 || best.Error > 9 || runnerUp - best.Error <= best.Error * 0.06)
        {
            // A caret or hover effect can change a small part of a stationary page.
            return changed <= next.Length / 40 && MostlyStationary(old, next)
                ? ScrollStep.Unchanged : ScrollStep.NoMatch;
        }
        shift = best.Shift;
        cut = best.Cut;
        return ScrollStep.Added;
    }

    // Blank margins can match perfectly at many offsets. Require at least
    // one aligned edge before spending a slot in the candidate shortlist.
    private bool Edge(int[] a, int p, int[] b, int q) =>
        p >= _columns && q >= _columns && Difference(a[p], a[p - _columns]) > 8 &&
        Difference(a[p - _columns], b[q - _columns]) <= 8;

    private Candidate Verify(int[] older, int[] newer, int first, int last, int dy)
    {
        int n = _columns, offset = dy * n;
        int samples = 0, loss = 0, edges = 0, rows = 0, top = last, bottom = first;
        for (int y = first; y <= last - dy; y++)
        {
            bool aligned = false;
            for (int p = y * n; p < (y + 1) * n; p++)
            {
                int q = p + offset;
                if (Difference(older[p], newer[p]) <= 10 && Difference(older[q], newer[q]) <= 10) continue;
                int error = Difference(older[q], newer[p]);
                loss += Math.Min(40, error);
                samples++;
                if (error > 8) continue;
                aligned = true;
                // Matching only flat background can suggest either direction.
                if (Edge(older, q, newer, p)) edges++;
            }
            if (!aligned) continue;
            rows++;
            top = Math.Min(top, y + dy);
            bottom = y + dy;
        }
        if (rows < 3 || edges < 3 || samples < 8) return new(dy, double.PositiveInfinity);
        return new(dy, (double)loss / samples, Math.Clamp((_last.Height + dy) / 2, top, bottom));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _last.Dispose();
        _previous?.Dispose();
        foreach (var strip in _strips) strip?.Dispose();
        _strips.Clear();
        _samples = _incoming = [];
        _undone = null;
    }
}
