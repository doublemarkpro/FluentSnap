using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace FluentSnap;

// DrawAppIcon supplies PNGs with hand-adjusted strokes at small sizes.
// Preserve each frame's alpha and geometry, including the 256 px ICO entry.
internal static class ThemeIconArtwork
{
    private static readonly SortedDictionary<int, byte[]> Frames = ReadFrames();

    private static SortedDictionary<int, byte[]> ReadFrames()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Assets", "FluentSnap.ico"));
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x10000) throw new InvalidDataException("图标格式无效。");
        int count = reader.ReadUInt16();
        var frames = new SortedDictionary<int, byte[]>();
        for (int i = 0; i < count; i++)
        {
            stream.Position = 6 + i * 16;
            int edge = reader.ReadByte();
            stream.Position += 7;
            int length = reader.ReadInt32();
            stream.Position = reader.ReadUInt32();
            if (length <= 0 || length > stream.Length - stream.Position) throw new InvalidDataException("图标不完整。");
            frames.Add(edge == 0 ? 256 : edge, reader.ReadBytes(length));
        }
        return frames;
    }

    internal static byte[] Png(int edge, uint? rgb)
    {
        var original = Frames.FirstOrDefault(f => f.Key >= edge).Value ?? Frames.Last().Value;
        return rgb is uint color ? Tint(original, color) : original;
    }

    private static byte[] Tint(byte[] png, uint rgb)
    {
        // Map the original blue midtones to the seed. Keep white brackets
        // and highlights white, and leave contrast for pale or black seeds.
        var white = new Vector3(255);
        var seed = new Vector3((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        float level = Vector3.Dot(seed, new Vector3(.213f, .715f, .072f));
        if (level > 134) seed *= 134 / level;
        if (level < 65) seed = Vector3.Lerp(seed, white, (65 - level) / (255 - level));
        Span<Vector3> tones = stackalloc Vector3[256];
        for (int i = 0; i < tones.Length; i++)
            tones[i] = i <= 103 ? seed * (i / 103f) : Vector3.Lerp(seed, white, (i - 103) / 152f);

        using var input = new MemoryStream(png, writable: false);
        using var bitmap = new Bitmap(input);
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[data.Stride * data.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int value = (54 * pixels[i + 2] + 183 * pixels[i + 1] + 19 * pixels[i] + 128) >> 8;
                Vector3 color = tones[value];
                pixels[i] = (byte)MathF.Round(color.Z);
                pixels[i + 1] = (byte)MathF.Round(color.Y);
                pixels[i + 2] = (byte)MathF.Round(color.X);
            }
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        }
        finally { bitmap.UnlockBits(data); }
        using var output = new MemoryStream();
        bitmap.Save(output, ImageFormat.Png);
        return output.ToArray();
    }

    internal static byte[] CreateIco(uint rgb)
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        writer.Write(0x10000); // reserved, type = icon
        writer.Write((ushort)Frames.Count);
        int offset = 6 + 16 * Frames.Count;
        foreach (var (edge, original) in Frames)
        {
            var png = Tint(original, rgb);
            writer.Write((byte)(edge % 256));
            writer.Write((byte)(edge % 256));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(png.Length);
            writer.Write(offset);
            long next = output.Position;
            output.Position = offset;
            writer.Write(png);
            offset += png.Length;
            output.Position = next;
        }
        return output.ToArray();
    }
}
