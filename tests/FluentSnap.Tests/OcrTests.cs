using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using FluentSnap.Capture;

internal static class OcrTests
{
    public static async Task RunAsync()
    {
        Check(TextRecognizer.NormalizeLine("  你 好 ， 世 界 ！  ") == "你好，世界！", "Chinese spaces");
        Check(TextRecognizer.NormalizeLine("  识 别   Windows Capture   文 字 ") == "识别 Windows Capture 文字",
            "Mixed word spacing");
        Check(TextRecognizer.NormalizeLine("Test   ( OCR ) .") == "Test (OCR).", "English punctuation");
        Check(TextRecognizer.NormalizeLine("7 . 6 公 里 8 : 30") == "7.6 公里 8:30", "Number spacing");
        Console.WriteLine("PASS OcrSpacing");

        using var blank = new Bitmap(320, 80);
        try
        {
            await TextRecognizer.RecognizeAsync(blank, token: new CancellationToken(true));
            throw new InvalidOperationException("Cancelled OCR returned normally");
        }
        catch (OperationCanceledException) { }
        try
        {
            await TextRecognizer.RecognizeAsync(blank, "not/a/language");
            throw new InvalidOperationException("Invalid language was accepted");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("识别语言")) { }
        Console.WriteLine("PASS OcrCancellationAndInvalidLanguage");

        var languages = TextRecognizer.Languages;
        if (languages.Count == 0)
        {
            Console.WriteLine("SKIP Windows OCR model unavailable");
            return;
        }
        Check(await TextRecognizer.RecognizeAsync(blank) == "", "Empty bitmap returned text");
        Console.WriteLine("PASS OcrBlankImage");

        var zh = languages.FirstOrDefault(l => l.StartsWith("zh-", StringComparison.OrdinalIgnoreCase));
        var en = languages.FirstOrDefault(l => l.StartsWith("en-", StringComparison.OrdinalIgnoreCase));
        if (zh == null && en == null)
        {
            Console.WriteLine("SKIP No Chinese or English OCR language installed");
            return;
        }
        using var font = new Font(zh != null ? "Microsoft YaHei UI" : "Segoe UI", 24, GraphicsUnit.Pixel);
        using var mixed = new Bitmap(840, 180, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(mixed))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            if (zh != null) g.DrawString("你好世界", font, Brushes.Black, 25, 10);
            g.DrawString("Windows Capture Test 123", font, Brushes.Black, 25, 46);
            if (zh != null)
            {
                g.DrawString("清晰截图，轻松贴图！", font, Brushes.Black, 25, 82);
                g.DrawString("文字识别 ABC 2026", font, Brushes.Black, 25, 118);
            }
        }
        var result = await TextRecognizer.RecognizeAsync(mixed, zh ?? en);
        Check(result.Contains("Windows", StringComparison.OrdinalIgnoreCase), $"English not detected: {result}");
        if (zh != null)
            Check(result.Contains("你好世界") && result.Contains(Environment.NewLine), $"Chinese not detected: {result}");
        Check(mixed.GetPixel(0, 0).ToArgb() == Color.White.ToArgb(), "OCR modified or disposed its input");
        Console.WriteLine($"PASS OcrWindowsModel ({zh ?? en})");

        // Repeat the same line at the first tile seams and beyond Windows' dimension
        // limit. Position, rather than string equality, must determine duplication.
        int[] rows = [40, 656, 1232, 3984, 7888, 11792, 14140];
        using var tall = new Bitmap(460, 14220, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(tall))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            foreach (int y in rows)
                g.DrawString(zh != null ? "你好世界" : "Windows Capture", font, Brushes.Black, 25, y);
        }
        string tallText = await TextRecognizer.RecognizeAsync(tall, zh ?? en);
        Check(tallText.Split(Environment.NewLine).Length == rows.Length, $"Missing or repeated line: {tallText}");
        Console.WriteLine("PASS OcrTileSeamsAndLongImage");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
