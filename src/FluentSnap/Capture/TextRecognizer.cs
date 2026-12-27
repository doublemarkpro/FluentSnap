using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace FluentSnap.Capture;

internal static class TextRecognizer
{
    internal static IReadOnlyList<string> Languages
    {
        get
        {
            try { return OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag).ToArray(); }
            catch (Exception ex) when (ex is COMException or TypeLoadException) { return []; }
        }
    }

    // The caller keeps the source bitmap alive and unchanged until the task completes.
    internal static Task<string> RecognizeAsync(Bitmap image, string? languageTag = null,
        CancellationToken token = default) => Task.Run(async () =>
    {
        try
        {
            var engine = CreateEngine(languageTag);
            bool chinese = engine.RecognizerLanguage.LanguageTag.StartsWith("zh-", StringComparison.OrdinalIgnoreCase);
            var output = new StringBuilder();
            int limit = (int)OcrEngine.MaxImageDimension;
            // Give small UI text enough resolution in a single pass. Only
            // scale modest crops, and resample directly into each tile.
            bool enlarge = image.Width <= 1600 && (long)image.Width * image.Height <= 4_194_304;
            int width = Math.Min(limit, enlarge ? (image.Width * 3 + 1) / 2 : image.Width);
            double ratio = (double)width / image.Width;
            int height = Math.Max(1, (int)Math.Round(image.Height * ratio));
            // Cap the temporary BGRA buffer at 16 MiB regardless of scroll length.
            // Tall, narrow frames make small text difficult for the Windows model.
            int tileHeight = Math.Min(Math.Min(768, limit), 4_194_304 / width);
            int overlap = Math.Min(96, tileHeight / 6);
            byte[] pixels = new byte[width * Math.Min(height, tileHeight) * 4];

            int next = 0;
            while (next < height)
            {
                token.ThrowIfCancellationRequested();
                int top = Math.Max(0, next - overlap);
                int bottom = Math.Min(height, top + tileHeight);
                int end = bottom == height ? height : bottom - overlap;
                var source = RectangleF.FromLTRB(0, (float)(top / ratio), image.Width, (float)(bottom / ratio));
                var result = await ReadTileAsync(engine, image, source, width, bottom - top, pixels, token);

                double angle = (result.TextAngle ?? 0) * Math.PI / 180;
                double cx = width * 0.5, cy = (bottom - top) * 0.5;
                foreach (var line in result.Lines)
                {
                    if (line.Words.Count == 0) continue;
                    if (top > 0 || bottom < height)
                    {
                        // Each tile estimates a different text angle. Map word centers
                        // back to image coordinates before deciding who owns a line.
                        var bounds = line.Words[0].BoundingRect;
                        double y = top + cy + (bounds.X + bounds.Width * 0.5 - cx) * Math.Sin(angle)
                            + (bounds.Y + bounds.Height * 0.5 - cy) * Math.Cos(angle);
                        // A few pixels of OCR jitter should not omit or duplicate a line.
                        if (bottom < height && Math.Abs(y - end) < 4)
                            end = Math.Min(end + 8, bottom - overlap / 2);
                        if (y < next || y >= end) continue;
                    }
                    string text = NormalizeLine(chinese ? JoinWords(line) : line.Text);
                    if (text.Length == 0) continue;
                    if (output.Length != 0) output.AppendLine();
                    output.Append(text);
                }
                next = end;
            }
            token.ThrowIfCancellationRequested();
            return output.ToString();
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex)
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("无法识别文字，请缩小选区或检查 Windows 的文字识别语言包。", ex);
        }
    }, token);

    private static OcrEngine CreateEngine(string? languageTag)
    {
        if (!string.IsNullOrWhiteSpace(languageTag))
        {
            if (Language.IsWellFormed(languageTag) &&
                OcrEngine.TryCreateFromLanguage(new Language(languageTag)) is { } requested) return requested;
            throw new InvalidOperationException("所选识别语言不可用，请在 Windows 设置中添加相应的文字识别语言包。");
        }
        // The Windows Chinese model can read mixed Chinese and Latin text.
        var available = OcrEngine.AvailableRecognizerLanguages;
        var chinese = available.FirstOrDefault(l => l.LanguageTag.StartsWith("zh-", StringComparison.OrdinalIgnoreCase));
        return (chinese == null ? null : OcrEngine.TryCreateFromLanguage(chinese))
            ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? (available.Count == 0 ? null : OcrEngine.TryCreateFromLanguage(available[0]))
            ?? throw new InvalidOperationException("未找到可用的识别语言，请先在 Windows 设置中添加文字识别语言包。");
    }

    private static string JoinWords(OcrLine line)
    {
        // Some models split a number or Latin word into several tokens.
        // Preserve a space when the original glyphs are actually separated.
        var text = new StringBuilder();
        OcrWord? previous = null;
        foreach (var word in line.Words)
        {
            if (word.Text.Length == 0) continue;
            if (previous != null)
            {
                var a = previous.BoundingRect;
                var b = word.BoundingRect;
                double gap = b.Left - a.Right;
                bool digits = char.IsAsciiDigit(text[^1]) && char.IsAsciiDigit(word.Text[0]);
                double threshold = digits && (word.Text.Length == 1 || previous.Text.Length == 1) ? 0.34 : 0.13;
                bool adjacent = gap >= -2 && gap < Math.Min(a.Height, b.Height) * threshold &&
                    char.IsAsciiLetterOrDigit(text[^1]) && char.IsAsciiLetterOrDigit(word.Text[0]);
                if (!adjacent) text.Append(' ');
            }
            text.Append(word.Text);
            previous = word;
        }
        return text.ToString();
    }

    private static async Task<OcrResult> ReadTileAsync(OcrEngine engine, Bitmap image, RectangleF source,
        int width, int height, byte[] pixels, CancellationToken token)
    {
        // Draw directly into a reusable top-down BGRA buffer. Flatten transparent
        // input against white and unpin before yielding to the WinRT operation.
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var tile = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, handle.AddrOfPinnedObject());
            using var g = Graphics.FromImage(tile);
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, new RectangleF(0, 0, width, height), source, GraphicsUnit.Pixel);
        }
        finally { handle.Free(); }
        token.ThrowIfCancellationRequested();
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(0, width * height * 4),
            BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
        return await engine.RecognizeAsync(bitmap).AsTask(token);
    }

    internal static string NormalizeLine(string raw)
    {
        static bool Han(char c) => c is >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff';
        const string punctuation = "，。！？、：；（）《》【】「」『』“”‘’…％．";
        var text = new StringBuilder(raw.Length);
        bool space = false;
        foreach (char c in raw)
        {
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (space && text.Length > 0)
            {
                char previous = text[^1];
                bool number = text.Length > 1 && ".,:".Contains(previous) && char.IsDigit(text[^2]) && char.IsDigit(c);
                if (!number && !(Han(previous) && Han(c)) && !punctuation.Contains(previous) && !punctuation.Contains(c)
                    && !"([{".Contains(previous) && !",.!?:;)]}".Contains(c)) text.Append(' ');
            }
            text.Append(c);
            space = false;
        }
        return text.ToString();
    }
}
