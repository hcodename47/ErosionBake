using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ErosionBake;

public static class HeightmapIO
{
    public static (float[] Pixels, int Width, int Height) Read(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream,
            BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad);
        BitmapSource source = decoder.Frames[0];
        int width = source.PixelWidth, height = source.PixelHeight;
        var pixels = new float[checked(width * height)];
        if (source.Format == PixelFormats.Gray32Float)
        {
            source.CopyPixels(pixels, checked(width * 4), 0);
        }
        else if (source.Format == PixelFormats.Gray16)
        {
            var data = new ushort[pixels.Length];
            source.CopyPixels(data, checked(width * 2), 0);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = data[i] / 65535f;
        }
        else if (source.Format == PixelFormats.Gray8)
        {
            var data = new byte[pixels.Length];
            source.CopyPixels(data, width, 0);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = data[i] / 255f;
        }
        else
        {
            // Preserve 16-bit channel precision for RGB heightmaps. Height is red;
            // no gamma/luminance transform, and alpha is not a height channel.
            source = new FormatConvertedBitmap(source, PixelFormats.Rgb48, null, 0);
            var data = new ushort[checked(pixels.Length * 3)];
            source.CopyPixels(data, checked(width * 6), 0);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = data[i * 3] / 65535f;
            Console.Error.WriteLine("Input has colour/palette channels: using red as height; alpha is ignored.");
        }
        if (pixels.Any(v => !float.IsFinite(v)))
            throw new ArgumentException("Input contains NaN or infinity.");
        return (pixels, width, height);
    }

    public static long Write(string path, float[] pixels, int width, int height, bool floating = false)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".png" or ".tif" or ".tiff"))
            throw new ArgumentException("Output must be .png, .tif or .tiff.");
        if (floating && extension == ".png") throw new ArgumentException("Float output requires .tif or .tiff.");
        if (floating)
        {
            WriteFloatTiff(path, pixels, width, height);
            return 0;
        }
        BitmapSource source;
        long clipped = 0;
        {
            var data = new ushort[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                float value = pixels[i];
                if (value < 0 || value > 1) clipped++;
                data[i] = (ushort)Math.Round(Math.Clamp(value, 0, 1) * 65535.0);
            }
            source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray16, null, data, checked(width * 2));
        }
        BitmapEncoder encoder = extension == ".png" ? new PngBitmapEncoder() :
            new TiffBitmapEncoder { Compression = TiffCompressOption.Zip };
        encoder.Frames.Add(BitmapFrame.Create(source));
        // Encode to a sibling temporary file so a failed encode leaves an existing output intact.
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Create(temporary)) encoder.Save(file);
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return clipped;
    }

    // WIC's TIFF encoder can silently quantize Gray32Float. Write a baseline,
    // uncompressed IEEE float TIFF ourselves to preserve the numerical data.
    private static void WriteFloatTiff(string path, float[] pixels, int width, int height)
    {
        const ushort count = 10;
        const uint dataOffset = 8 + 2 + count * 12 + 4;
        uint byteCount = checked((uint)pixels.Length * 4);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new BinaryWriter(File.Create(temporary)))
            {
                writer.Write((ushort)0x4949); writer.Write((ushort)42); writer.Write(8u);
                writer.Write(count);
                void Tag(ushort id, ushort type, uint value)
                { writer.Write(id); writer.Write(type); writer.Write(1u); writer.Write(value); }
                Tag(256, 4, (uint)width); Tag(257, 4, (uint)height);
                Tag(258, 3, 32); // BitsPerSample
                Tag(259, 3, 1); // Compression: none
                Tag(262, 3, 1); // PhotometricInterpretation: black is zero
                Tag(273, 4, dataOffset); Tag(277, 3, 1); // strip offset / samples per pixel
                Tag(278, 4, (uint)height); Tag(279, 4, byteCount);
                Tag(339, 3, 3); // SampleFormat: IEEE floating point
                writer.Write(0u);
                foreach (float value in pixels) writer.Write(value);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
