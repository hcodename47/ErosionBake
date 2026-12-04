using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ErosionBake;

internal static class SelfTests
{
    private static int checks;
    private static void Check(bool condition, string message)
    {
        checks++;
        if (!condition) throw new Exception("Self-test failed: " + message);
    }
    private static void Near(double actual, double expected, double tolerance, string message) =>
        Check(Math.Abs(actual - expected) <= tolerance, $"{message}: {actual} != {expected}");

    public static void Run()
    {
        var defaults = new Settings();
        defaults.Validate();
        float[] ramp = Enumerable.Range(0, 35).Select(i => 0.2f + i * 0.015f).ToArray();
        var disabled = Filter.Bake(ramp, 7, 5, defaults with { Strength = 0 });
        Check(ramp.SequenceEqual(disabled.Heights), "zero strength is an exact identity");
        Check(ramp.SequenceEqual(Filter.Bake(ramp, 7, 5, defaults with { Octaves = 0 }).Heights), "zero octaves identity");
        var serial = Filter.Bake(ramp, 7, 5, defaults, true, 1);
        var parallel = Filter.Bake(ramp, 7, 5, defaults, true, 4);
        Check(serial.Heights.SequenceEqual(parallel.Heights), "parallel evaluation is deterministic");
        Check(serial.Ridges!.SequenceEqual(parallel.Ridges!), "parallel ridge evaluation is deterministic");
        Check(!ramp.SequenceEqual(serial.Heights), "nonzero erosion changes the terrain");
        Check(!serial.Heights.SequenceEqual(Filter.Bake(ramp, 7, 5, defaults with { Seed = 17 }).Heights), "seed changes gullies");
        Check(serial.Ridges!.All(x => x >= 0 && x <= 1), "ridge range");

        // Closed-form checks of the shader equations, independent of raster baking.
        // Zero gully weight leaves the initial fade target, attenuated by the initial mask.
        var noGully = defaults with { GullyWeight = 0, Octaves = 1, InputRounding = 0 };
        var result = Filter.Evaluate(0.21, -0.33, 0.2, 0, 0.6, noGully);
        double mask = 1 - Math.Pow(1 - 0.2 * noGully.InputOnset, 2);
        Near(result.Delta, 0.6 * (1 - mask) * noGully.Strength * noGully.Scale, 1e-14, "one octave fade equation");
        Near(result.Magnitude, noGully.Strength * noGully.Scale, 1e-14, "one octave magnitude");
        var one = defaults with { Octaves = 1 };
        var p = Filter.Phacelle(0.31 / (one.Scale * one.CellScale), -0.47 / (one.Scale * one.CellScale), 1, 0,
            one.CellScale, one.Normalization, one.Seed);
        // On a very steep x slope, the input mask saturates to 1.
        var steep = Filter.Evaluate(0.31, -0.47, 100, 0, -0.4, one);
        Near(steep.Delta, p.Cos * one.GullyWeight * one.Strength * one.Scale, 1e-14, "fully masked gully equation");
        var full = Filter.Evaluate(0.31, -0.47, 0.2, -0.13, 0.7, defaults);
        Near(full.Magnitude, defaults.Strength * defaults.Scale * (1 - Math.Pow(defaults.Gain, defaults.Octaves)) / (1 - defaults.Gain),
            1e-14, "octave amplitude sum");
        var gainZero = Filter.Evaluate(0.31, -0.47, 0.2, -0.13, 0.7, defaults with { Gain = 0 });
        var oneOctave = Filter.Evaluate(0.31, -0.47, 0.2, -0.13, 0.7, defaults with { Octaves = 1 });
        Near(gainZero.Delta, oneOctave.Delta, 1e-14, "zero gain stops height contributions after octave one");
        foreach (double normalization in new[] { 0.0, 0.5, 1.0 })
        foreach (double coordinate in new[] { -12.3, -0.00001, 0, 0.99999, 42.1 })
        {
            var noise = Filter.Phacelle(coordinate, coordinate * 0.72, 0.6, 0.8, 0.7, normalization, 3);
            Check(double.IsFinite(noise.Cos) && double.IsFinite(noise.Sin) &&
                noise.Cos * noise.Cos + noise.Sin * noise.Sin <= 1 + 1e-12, "bounded finite Phacelle output");
        }
        var flat = Enumerable.Repeat(0.5f, 6).ToArray();
        double magnitude = full.Magnitude;
        float expectedFlat = (float)(0.5 + defaults.HeightOffset * magnitude / defaults.HeightScale);
        foreach (float value in Filter.Bake(flat, 3, 2, defaults).Heights)
            Near(value, expectedFlat, 1e-7, "flat mid-height offset has no false slope");
        foreach (var size in new[] { (1, 1), (1, 9), (11, 1), (3, 7) })
        {
            var data = Enumerable.Repeat(0.5f, size.Item1 * size.Item2).ToArray();
            Check(Filter.Bake(data, size.Item1, size.Item2, defaults).Heights.All(float.IsFinite), "tiny and rectangular input");
            Check(Filter.Bake(data, size.Item1, size.Item2, defaults with { InputOnset = 0, OctaveOnset = 0,
                RidgeRounding = 0, CreaseRounding = 0, Normalization = 1 }).Heights.All(float.IsFinite), "zero smoothing/onset safety");
        }
        bool rejected = false;
        try { Filter.Bake([float.NaN], 1, 1, defaults); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "reject non-finite input");
        rejected = false;
        try { (defaults with { Scale = 0 }).Validate(); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "reject zero scale");

        string directory = Path.Combine(Path.GetTempPath(), "ErosionBakeTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            float[] precision = [0, 1f / 65535, 128f / 65535, 0.25f, 0.5f, 1];
            foreach (var extension in new[] { ".png", ".tif" })
            {
                string path = Path.Combine(directory, "precision" + extension);
                HeightmapIO.Write(path, precision, 3, 2);
                var decoded = HeightmapIO.Read(path);
                Check(decoded.Width == 3 && decoded.Height == 2, "image dimensions");
                for (int i = 0; i < precision.Length; i++) Near(decoded.Pixels[i], precision[i], 0.5 / 65535 + 1e-8, "16-bit roundtrip");
                Check(decoded.Pixels[1] > 0 && decoded.Pixels[1] < 1f / 255, "16-bit precision survives decoding");
            }
            string floatPath = Path.Combine(directory, "float.tif");
            float[] floats = [-0.2f, 0.1234567f, 1.2f];
            HeightmapIO.Write(floatPath, floats, 3, 1, true);
            Check(HeightmapIO.Read(floatPath).Pixels.SequenceEqual(floats), "float TIFF preserves negative/out-of-range heights exactly");
            string clippedPath = Path.Combine(directory, "clip.png");
            Check(HeightmapIO.Write(clippedPath, floats, 3, 1) == 2, "clipping count");
            var clipped = HeightmapIO.Read(clippedPath).Pixels;
            Check(clipped[0] == 0 && clipped[2] == 1, "integer output clips without wraparound");
            string rgbPath = Path.Combine(directory, "rgb.png");
            ushort[] rgb = [1, 65535, 0, 12345, 0, 65535];
            var rgbImage = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Rgb48, null, rgb, 12);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(rgbImage));
            using (var stream = File.Create(rgbPath)) encoder.Save(stream);
            var red = HeightmapIO.Read(rgbPath).Pixels;
            Near(red[0], 1.0 / 65535, 1e-10, "RGB16 red-channel precision");
            Near(red[1], 12345.0 / 65535, 1e-7, "RGB16 selects red, not luminance");
        }
        finally
        {
            // Delete only the known files created by this test, no recursive removal.
            foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
        Console.WriteLine($"Passed {checks} checks (filter equations, determinism, boundaries, PNG/TIFF precision).");
    }
}
