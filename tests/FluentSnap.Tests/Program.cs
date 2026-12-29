using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using FluentSnap.Capture;
using FluentSnap.Editing;
using FluentSnap;
using Windows.Storage;
using Windows.Storage.Streams;

if (args is ["--verify-release", var release, var previous])
{
    await UpdateTests.VerifyPackagesAsync(release, previous);
    return;
}
if (args is ["--verify-window", var sample, var output])
{
    await WindowCornerTests.VerifySampleAsync(sample, output);
    return;
}

Run(OpaqueCaptureIsIndependent);
Run(TransparentPngRetainsAlpha);
Run(IndexedImageCanBeEdited);
Run(CoverIsOpaqueAndRoundsOutward);
Run(ReverseRectangleIsHollow);
Run(PenDrawsDotsAndSegments);
Run(ArrowHasSolidHeadAndShortens);
Run(PreviewMatchesExport);
Run(DragWorksInAllDirections);
Run(DragClipsToDesktopEdges);
Run(WindowHitTestRespectsZOrder);
Run(OverlayDoesNotChangeCapture);
HotkeyTests.Run();
WindowLifetimeTests.Run();
AppearanceTests.Run();
StartupRegistrationTests.Run();
PinTests.Run();
PinInteractionTests.Run();
OverlayTests.Run();
LoupeTests.Run();
CaptureInteractionTests.Run();
WindowCornerTests.Run();
CaptureWorkflowTests.Run();
ScrollStitchTests.Run();
await OcrTests.RunAsync();
PackageInstallerTests.Run();
await UpdateTests.RunAsync();
await PngSaveRoundTrip();
Console.WriteLine($"PASS {nameof(PngSaveRoundTrip)}");
await ClipboardImagePackage();
Console.WriteLine($"PASS {nameof(ClipboardImagePackage)}");

// Read the same payload that CopyAsync submits without touching the system clipboard.
static async Task ClipboardImagePackage()
{
    using var source = new Bitmap(35, 20);
    var edge = Color.FromArgb(95, 17, 73, 141);
    source.SetPixel(2, 1, edge);
    source.SetPixel(11, 8, Color.Orange);
    using var buffer = new InMemoryRandomAccessStream();
    var package = await ImageTransfer.CreateImagePackageAsync(source, buffer);
    var view = package.GetView();
    Check(view.Contains("PNG"), "Alpha-capable capture did not offer native PNG");
    using var png = await ImageTransfer.ReadImagePackageAsync(view);
    Check(png?.GetPixel(0, 0).A == 0, "Clipboard lost transparent corner");
    Pixel(png!, 2, 1, edge);

    // Reading and closing PNG must not invalidate the standard bitmap.
    var reference = await view.GetBitmapAsync();
    using var imageStream = await reference.OpenReadAsync();
    using var stream = imageStream.AsStreamForRead();
    using var decoded = new Bitmap(stream);
    Check(decoded.Size == source.Size, "Clipboard bitmap size changed");
    Pixel(decoded, 11, 8, Color.Orange);
    Pixel(decoded, 2, 1, edge);
    Check(decoded.GetPixel(0, 0).A == 0, "Clipboard lost alpha channel");

    using var opaque = new Bitmap(4, 3, PixelFormat.Format32bppRgb);
    using var ordinary = new InMemoryRandomAccessStream();
    var rgb = await ImageTransfer.CreateImagePackageAsync(opaque, ordinary);
    using var standard = await ImageTransfer.ReadImagePackageAsync(rgb.GetView());
    Check(standard?.Size == opaque.Size, "Ordinary bitmap read failed");
    Pixel(standard!, 0, 0, Color.Black);

    // Prefer the original PNG to the flattened bitmap supplied by other apps.
    var mixed = new Windows.ApplicationModel.DataTransfer.DataPackage();
    mixed.SetBitmap(RandomAccessStreamReference.CreateFromStream(ordinary));
    mixed.SetData("PNG", buffer.CloneStream());
    using var preferred = await ImageTransfer.ReadImagePackageAsync(mixed.GetView());
    Check(preferred?.Size == source.Size, "Bitmap shadowed the transparent PNG");
    Pixel(preferred!, 2, 1, edge);
    using var invalid = new InMemoryRandomAccessStream();
    mixed.SetData("PNG", invalid);
    using var fallback = await ImageTransfer.ReadImagePackageAsync(mixed.GetView());
    Check(fallback?.Size == opaque.Size, "Invalid PNG blocked standard bitmap fallback");

    using var bytes = new MemoryStream();
    source.Save(bytes, ImageFormat.Png);
    var legacy = ImageTransfer.CreateLegacyImagePackage(source, bytes);
    Check(legacy.ContainsImage(), "Missing legacy bitmap");
    Check(legacy.TryGetData<MemoryStream>("PNG", false, out var raw), "Missing legacy PNG");
    using var legacyPng = new Bitmap(raw!);
    Pixel(legacyPng, 2, 1, edge);
}

static async Task PngSaveRoundTrip()
{
    string path = Path.Combine(Path.GetTempPath(), $"FluentSnap-{Guid.NewGuid():N}.png");
    await File.WriteAllBytesAsync(path, new byte[65536]);
    try
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var source = new Bitmap(100, 50, PixelFormat.Format32bppRgb);
        using var output = MarkRenderer.Render(source,
            [new Mark(MarkTool.Cover, Color.Gold, 3, [new(20, 20), new(80, 40)])]);
        var edge = Color.FromArgb(112, 80, 47, 181);
        output.SetPixel(0, 0, Color.FromArgb(0));
        output.SetPixel(2, 1, edge);
        await ImageTransfer.SaveAsync(file, output);
        using var image = new Bitmap(path);
        Check(image.RawFormat.Guid == ImageFormat.Png.Guid && image.Size == source.Size, "PNG format or size changed");
        Check(new FileInfo(path).Length < 65536, "Stale data in saved file");
        Pixel(image, 30, 30, Color.Gold);
        Pixel(image, 10, 10, Color.Black);
        Check(image.GetPixel(0, 0).A == 0, "Saved PNG lost transparent corner");
        Pixel(image, 2, 1, edge);
    }
    finally
    {
        File.Delete(path);
    }
}

static void Run(Action test, [CallerArgumentExpression(nameof(test))] string? name = null)
{
    test();
    Console.WriteLine($"PASS {name}");
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static void Pixel(Bitmap image, int x, int y, Color expected)
{
    var pixel = image.GetPixel(x, y);
    Check(pixel.ToArgb() == expected.ToArgb(), $"({x}, {y}) expected {expected}, got {pixel}");
}

static void DragWorksInAllDirections()
{
    Size size = new(100, 80);
    Rectangle expected = new(10, 5, 45, 25);
    (Point Start, Point End)[] diagonals = [(new(10, 5), new(55, 30)), (new(10, 30), new(55, 5))];
    foreach (var (start, end) in diagonals)
    {
        Check(Selection.DragBounds(start, end, size) == expected, "Forward drag changed bounds");
        Check(Selection.DragBounds(end, start, size) == expected, "Reverse drag changed bounds");
    }
}

static void DragClipsToDesktopEdges()
{
    Size size = new(100, 80);
    Check(Selection.DragBounds(new(99, 79), new(0, 0), size) == new Rectangle(Point.Empty, size),
        "Last row or column missing");
    Check(Selection.DragBounds(new(5, 8), new(112, -1), size) == new Rectangle(5, 0, 95, 8),
        "Selection escaped desktop bounds");
    Check(Selection.DragBounds(new(99, 79), new(99, 79), size).IsEmpty, "Click became a drag");
}

static void WindowHitTestRespectsZOrder()
{
    Rectangle front = new(10, 5, 30, 20), back = new(0, 0, 50, 50);
    List<Rectangle> windows = [front, back];
    Check(Selection.WindowAt(windows, new(20, 10)) == front, "Selected a covered window");
    Check(Selection.WindowAt(windows, new(40, 10)) == back, "Window includes its right edge");
    Check(Selection.WindowAt(windows, new(60, 60)).IsEmpty, "Selected an empty area");
}

static void OverlayDoesNotChangeCapture()
{
    using var source = new Bitmap(60, 40, PixelFormat.Format32bppRgb);
    using (var fill = Graphics.FromImage(source))
        fill.Clear(Color.Beige);
    using var preview = new Bitmap(60, 40);
    using (var canvas = Graphics.FromImage(preview))
        Selection.DrawFrame(canvas, source, new(10, 10, 30, 20), 1.5f);
    Pixel(preview, 20, 15, Color.Beige);
    Check(preview.GetPixel(5, 5).R < Color.Beige.R, "Outside of selection was not dimmed");
    Pixel(source, 5, 5, Color.Beige);
    Pixel(source, 10, 10, Color.Beige);
}

static void OpaqueCaptureIsIndependent()
{
    using var source = new Bitmap(20, 14, PixelFormat.Format32bppRgb);
    source.SetPixel(3, 5, Color.Orange);
    using var output = MarkRenderer.Render(source, []);
    Check(output.Size == source.Size, "Capture size changed");
    Check(output.PixelFormat == PixelFormat.Format32bppArgb, "Unconverted RGB pixel format");
    Pixel(output, 0, 0, Color.Black);
    Pixel(output, 3, 5, Color.Orange);
    output.SetPixel(3, 5, Color.Gray);
    Pixel(source, 3, 5, Color.Orange);
}

static void IndexedImageCanBeEdited()
{
    using var source = new Bitmap(16, 16, PixelFormat.Format8bppIndexed);
    var palette = source.Palette;
    palette.Entries[0] = Color.Gold;
    source.Palette = palette;
    using var output = MarkRenderer.Render(source,
        [new Mark(MarkTool.Cover, Color.Black, 1, [new(0, 0), new(8, 8)])]);
    Pixel(output, 0, 0, Color.Black);
    Pixel(output, 8, 8, Color.Gold);
    Pixel(source, 0, 0, Color.Gold);
}

static void TransparentPngRetainsAlpha()
{
    using var original = new Bitmap(20, 20);
    var translucent = Color.FromArgb(95, 255, 0, 0);
    original.SetPixel(2, 4, translucent);
    using var stream = new MemoryStream();
    original.Save(stream, ImageFormat.Png);
    stream.Position = 0;
    using var decoded = new Bitmap(stream);
    using var output = MarkRenderer.Render(decoded,
        [new Mark(MarkTool.Cover, Color.Blue, 1, [new(5, 6), new(10, 10)])]);
    Pixel(output, 2, 4, translucent);
    Pixel(output, 6, 8, Color.Blue);
    Check(output.GetPixel(0, 0).A == 0 && decoded.GetPixel(6, 8).A == 0, "Lost transparency");
}

static void CoverIsOpaqueAndRoundsOutward()
{
    using var source = new Bitmap(20, 10);
    using var output = MarkRenderer.Render(source,
        [new Mark(MarkTool.Cover, Color.FromArgb(7, Color.Green), 3, [new(12.1f, 8), new(-5, 2.9f)])]);
    for (int y = 0; y < source.Height; y++)
    for (int x = 0; x < source.Width; x++)
    {
        if (x < 13 && y >= 2 && y < 8)
            Pixel(output, x, y, Color.Green);
        else
            Check(output.GetPixel(x, y).A == 0, "Cover crossed the selection");
    }
}

static void ReverseRectangleIsHollow()
{
    using var source = new Bitmap(32, 32);
    using var output = MarkRenderer.Render(source,
        [new Mark(MarkTool.Rectangle, Color.Red, 4, [new(25, 20), new(4, 8)])]);
    Pixel(output, 4, 12, Color.Red);
    Pixel(output, 17, 20, Color.Red);
    Check(output.GetPixel(15, 14).A == 0, "Rectangle interior was filled");
}

static void PenDrawsDotsAndSegments()
{
    using var source = new Bitmap(32, 32);
    using var output = MarkRenderer.Render(source,
    [
        new Mark(MarkTool.Pen, Color.Red, 5, [new(5, 28)]),
        new Mark(MarkTool.Pen, Color.Black, 5, [new(3, 5), new(20, 5), new(20, 29)]),
        new Mark(MarkTool.Pen, Color.Blue, 4, [])
    ]);
    Pixel(output, 5, 28, Color.Red);
    Pixel(output, 12, 5, Color.Black);
    Pixel(output, 20, 12, Color.Black);
    Check(output.GetPixel(12, 16).A == 0, "Pen skipped a waypoint");
}

static void ArrowHasSolidHeadAndShortens()
{
    using var source = new Bitmap(64, 52);
    using var output = MarkRenderer.Render(source,
    [
        new Mark(MarkTool.Arrow, Color.Blue, 4, [new(57, 16), new(5, 16)]),
        new Mark(MarkTool.Arrow, Color.Green, 12, [new(30, 40), new(30, 46)]),
        new Mark(MarkTool.Arrow, Color.Red, 4, [new(2, 2), new(2, 2)])
    ]);
    Pixel(output, 46, 16, Color.Blue);
    Pixel(output, 20, 21, Color.Blue);
    Pixel(output, 15, 16, Color.Blue);
    Pixel(output, 30, 43, Color.Green);
    Check(output.GetPixel(30, 38).A == 0 && output.GetPixel(2, 2).A == 0, "Arrow overran the tail");
}

static void PreviewMatchesExport()
{
    using var source = new Bitmap(24, 24);
    Mark[] marks =
    [
        new(MarkTool.Pen, Color.Orange, 4, [new(2, 2), new(20, 20)]),
        new(MarkTool.Cover, Color.Blue, 1, [new(10, 10), new(16, 16)])
    ];
    using var preview = (Bitmap)source.Clone();
    using (var canvas = Graphics.FromImage(preview))
    {
        canvas.SmoothingMode = SmoothingMode.HighSpeed;
        var initial = canvas.SmoothingMode;
        foreach (var mark in marks)
            MarkRenderer.Draw(canvas, mark);
        Check(canvas.SmoothingMode == initial && canvas.CompositingMode == CompositingMode.SourceOver,
            "Preview altered the caller's rendering state");
    }

    using var output = MarkRenderer.Render(source, marks);
    Pixel(output, 12, 12, Color.Blue);
    for (int y = 0; y < source.Height; y++)
    for (int x = 0; x < source.Width; x++)
        Pixel(preview, x, y, output.GetPixel(x, y));
}
