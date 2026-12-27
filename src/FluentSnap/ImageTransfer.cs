using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace FluentSnap;

internal static class ImageTransfer
{
    private const string PngFormat = "PNG";

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();
    public static uint ClipboardSequence => GetClipboardSequenceNumber();

    public static async Task<Bitmap?> OpenAsync(nint hwnd)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".bmp" })
            picker.FileTypeFilter.Add(extension);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        var file = await picker.PickSingleFileAsync();
        if (file == null) return null;

        return await Task.Run(() =>
        {
            using var source = new Bitmap(file.Path);
            if ((long)source.Width * source.Height > 80_000_000)
                throw new InvalidDataException("图片超过 8000 万像素，请先缩小图片。");
            // Detach from the input file so it is not locked while annotating.
            return Detach(source);
        });
    }

    public static async Task<StorageFile?> PickSaveFileAsync(nint hwnd)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SuggestedFileName = $"FluentSnap_{DateTime.Now:yyyyMMdd_HHmmss}"
        };
        picker.FileTypeChoices.Add("PNG 图片", new[] { ".png" });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        return await picker.PickSaveFileAsync();
    }

    public static async Task SaveAsync(StorageFile file, Bitmap bitmap)
    {
        using var transaction = await file.OpenTransactedWriteAsync();
        transaction.Stream.Size = 0;
        using var stream = transaction.Stream.AsStreamForWrite();
        await Task.Run(() => bitmap.Save(stream, ImageFormat.Png));
        await stream.FlushAsync();
        await transaction.CommitAsync();
    }

    internal static async Task<DataPackage> CreateImagePackageAsync(Bitmap bitmap, InMemoryRandomAccessStream buffer)
    {
        // The encoder owns the cloned cursor, while the original stream lives through Clipboard.Flush.
        using var stream = buffer.CloneStream().AsStreamForWrite();
        await Task.Run(() => bitmap.Save(stream, ImageFormat.Png));
        await stream.FlushAsync();
        buffer.Seek(0);
        var package = new DataPackage();
        // Native bitmap conversion can flatten the transparent corners of a window.
        // Offer PNG first. CloneStream shares its bytes but gives each format its own cursor.
        if (Image.IsAlphaPixelFormat(bitmap.PixelFormat))
            package.SetData(PngFormat, buffer.CloneStream());
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(buffer));
        return package;
    }

    public static async Task CopyAsync(Bitmap bitmap)
    {
        using var buffer = new InMemoryRandomAccessStream();
        var package = await CreateImagePackageAsync(bitmap, buffer);
        try
        {
            if (Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsRoamable = false, IsAllowedInHistory = true }))
            {
                Clipboard.Flush();
                return;
            }
        }
        catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A hotkey capture may complete while another app is in the foreground.
        }
        buffer.Seek(0);
        using var png = new MemoryStream(checked((int)buffer.Size));
        using (var input = buffer.AsStreamForRead()) await input.CopyToAsync(png);
        Forms.Clipboard.SetDataObject(CreateLegacyImagePackage(bitmap, png), true, 4, 60);
    }

    internal static Forms.DataObject CreateLegacyImagePackage(Bitmap bitmap, MemoryStream png)
    {
        png.Position = 0;
        var data = new Forms.DataObject();
        data.SetData(PngFormat, false, png);
        data.SetImage(bitmap);
        return data;
    }

    // A draw-to-copy round trip would premultiply and round semi-transparent edge colors.
    private static Bitmap Detach(Bitmap source) =>
        source.Clone(new Rectangle(Point.Empty, source.Size), PixelFormat.Format32bppArgb);

    private static Bitmap Decode(Stream stream)
    {
        stream.Position = 0;
        using var source = new Bitmap(stream);
        if ((long)source.Width * source.Height > 80_000_000)
            throw new InvalidDataException("图片过大，请先缩小图片。");
        return Detach(source);
    }

    private static bool CanTryNextFormat(Exception ex) =>
        ex is ExternalException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or IOException or NotSupportedException;

    internal static async Task<Bitmap?> ReadImagePackageAsync(DataPackageView view)
    {
        if (view.Contains(PngFormat))
        {
            try
            {
                using var png = await view.GetDataAsync(PngFormat) as IRandomAccessStream;
                if (png != null)
                {
                    using var stream = png.AsStreamForRead();
                    return await Task.Run(() => Decode(stream));
                }
            }
            catch (Exception ex) when (CanTryNextFormat(ex))
            {
                // A third-party PNG entry may be unavailable or malformed.
            }
        }
        if (!view.Contains(StandardDataFormats.Bitmap)) return null;
        var reference = await view.GetBitmapAsync();
        using var data = await reference.OpenReadAsync();
        using var bitmap = data.AsStreamForRead();
        return await Task.Run(() => Decode(bitmap));
    }

    public static async Task<Bitmap?> ReadClipboardAsync()
    {
        try
        {
            var image = await ReadImagePackageAsync(Clipboard.GetContent());
            if (image != null) return image;
        }
        catch (Exception ex) when (CanTryNextFormat(ex))
        {
            // A clipboard hotkey in the tray can lack WinRT foreground access.
        }
        try
        {
            if (Forms.Clipboard.TryGetData<MemoryStream>(PngFormat, out var png))
                using (png) return await Task.Run(() => Decode(png));
        }
        catch (Exception ex) when (CanTryNextFormat(ex))
        {
            // Native bitmap remains available if PNG is unsupported.
        }
        using var legacy = Forms.Clipboard.GetImage();
        return legacy == null ? null : new Bitmap(legacy);
    }
}
