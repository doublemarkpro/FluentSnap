using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using FluentSnap.Capture;

internal static class ScrollStitchTests
{
    public static void Run()
    {
        using var page = Pattern(107, 1200);
        using var first = View(page, 0);
        using var stitcher = new ScrollStitcher(first);
        Check(stitcher.Add(first) == ScrollStep.Unchanged, "Duplicate frame appended");
        first.SetPixel(10, 20, Color.White);
        foreach (int y in new[] { 73, 120, 121, 231 })
        {
            using var next = View(page, y);
            Check(stitcher.Add(next) == ScrollStep.Added, $"Aligned frame rejected at {y}");
            Check(stitcher.Height == 220 + y, $"Incorrect shift at {y}");
        }
        Check(stitcher.Count == 5, "Initial frame not counted");
        using var actual = stitcher.Render();
        using var expected = View(page, 0, 451);
        Equal(actual, expected);
        Console.WriteLine("PASS ScrollExactSeamsAndStickyBars");

        using var reverse = View(page, 190);
        using var skip = View(page, 799);
        using var unrelated = Pattern(107, 220, 42);
        using var mismatch = new Bitmap(105, 220);
        foreach (var invalid in new[] { reverse, skip, unrelated, mismatch })
            Check(stitcher.Add(invalid) == ScrollStep.NoMatch, "Invalid or reversed scroll appended");
        Check(stitcher.Count == 5 && stitcher.Height == 451, "Rejected frame changed document");
        Check(stitcher.Undo() && !stitcher.Undo() && stitcher.Count == 4, "Single undo failed");
        using var hovering = View(page, 231);
        using (var g = Graphics.FromImage(hovering)) g.FillEllipse(Brushes.Blue, 16, 100, 20, 25);
        Check(stitcher.Add(hovering) == ScrollStep.Unchanged && stitcher.WaitingAfterUndo && stitcher.Count == 4,
            "A cursor highlight restored the undone page");
        Console.WriteLine("PASS ScrollUndoIgnoresHover");
        using var retry = View(page, 221);
        Check(stitcher.Add(retry) == ScrollStep.Added, "Cannot continue after undo");
        using var retried = stitcher.Render();
        using var expectedRetry = View(page, 0, 441);
        Equal(retried, expectedRetry);
        using var preview = stitcher.Preview(new Size(94, 88));
        using var pixel = stitcher.Preview(new Size(1, 1));
        Check(preview.Size == new Size(21, 88) && pixel.Size == new Size(1, 1), "Preview dimensions incorrect");
        Check(preview.GetPixel(5, 0).B > 220 && preview.GetPixel(5, preview.Height - 1).R > 220, "Lost header/footer in preview");
        Console.WriteLine("PASS ScrollRejectionUndoAndPreview");

        using var flat = new Bitmap(170, 220);
        using (var g = Graphics.FromImage(flat)) g.Clear(Color.White);
        using var blank = new ScrollStitcher(flat);
        Check(blank.Add(flat) == ScrollStep.Unchanged, "Flat image changed");
        using var tile = Pattern(107, 20);
        using var repeated = new Bitmap(107, 640);
        using (var g = Graphics.FromImage(repeated))
            for (int i = 0; i < repeated.Height; i += tile.Height) g.DrawImageUnscaled(tile, 0, i);
        using var a = View(repeated, 0);
        using var b = View(repeated, 51);
        using var periodic = new ScrollStitcher(a);
        Check(periodic.Add(b) == ScrollStep.NoMatch, "Ambiguous repeated rows produced a seam");
        Console.WriteLine("PASS ScrollAmbiguousAndEmpty");

        using var list = Tasks();
        using var listA = View(list, 0, 380);
        using var listB = View(list, 120, 380);
        using var listC = View(list, 289, 380);
        using var numbered = new ScrollStitcher(listA);
        using (var exact = numbered.Render()) Equal(exact, listA);
        Check(numbered.Add(listB) == ScrollStep.Added && numbered.Height == 500, "Repeated list with unique numbers lost alignment");
        using (var joined = numbered.Render())
        using (var original = View(list, 0, 500)) Equal(joined, original);
        var noise = new Random(2026);
        for (int i = 0; i < 300; i++) listC.SetPixel(noise.Next(listC.Width), noise.Next(listC.Height), Color.Gray);
        Check(numbered.Add(listC) == ScrollStep.Added && numbered.Height == 669, "Small pixel noise confused scroll direction");
        Console.WriteLine("PASS ScrollListAndNoise");

        using var longPage = Pattern(24, 32000);
        using var origin = View(longPage, 0, 2000);
        using var tall = new ScrollStitcher(origin);
        for (int i = 1; i <= 20; i++)
        {
            using var part = View(longPage, i * 1400, 2000);
            Check(tall.Add(part) == ScrollStep.Added, "Rejected valid narrow viewport");
        }
        using var overflow = View(longPage, 28001, 2000);
        Check(tall.Add(overflow) == ScrollStep.Limit && tall.Height == 30_000 && tall.Count == 21, "Length cap failed");
        Check(tall.Undo() && tall.Height == 28_600, "Cannot recover from limit");
        Console.WriteLine("PASS ScrollLengthLimit");
    }

    private static Bitmap Tasks()
    {
        var result = new Bitmap(530, 900);
        using var g = Graphics.FromImage(result);
        g.Clear(Color.White);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe UI", 16, GraphicsUnit.Pixel);
        for (int i = 0; i < 22; i++)
        {
            g.DrawString($"Task {i + 11}    Review the selected paragraph", font, Brushes.DarkSlateBlue, 20, 5 + i * 40);
            g.DrawLine(Pens.LightGray, 18, 34 + i * 40, 480, 34 + i * 40);
        }
        return result;
    }

    private static Bitmap Pattern(int width, int height, int seed = 13)
    {
        var result = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        var rng = new Random(seed);
        using var g = Graphics.FromImage(result);
        using var pen = new Pen(Color.Black);
        for (int y = 0; y < height; y++)
        {
            pen.Color = Color.FromArgb(rng.Next(256), rng.Next(256), rng.Next(256));
            g.DrawLine(pen, 0, y, width, y);
        }
        return result;
    }

    private static Bitmap View(Bitmap page, int top, int height = 220)
    {
        var result = new Bitmap(page.Width, height, PixelFormat.Format32bppRgb);
        using var g = Graphics.FromImage(result);
        g.DrawImageUnscaled(page, 0, 19 - top);
        g.FillRectangle(Brushes.Blue, 0, 0, result.Width, 19);
        g.FillRectangle(Brushes.Red, 0, result.Height - 25, result.Width, 25);
        return result;
    }

    private static void Equal(Bitmap a, Bitmap b)
    {
        Check(a.Size == b.Size, "Output size differs from original");
        for (int y = 0; y < a.Height; y++)
        for (int x = 0; x < a.Width; x++)
            if (a.GetPixel(x, y).ToArgb() != b.GetPixel(x, y).ToArgb())
                throw new InvalidOperationException($"Scroll mismatch at {x}, {y}");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
