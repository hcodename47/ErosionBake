using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ErosionBake.Gui;

internal static class GuiTests
{
    public static void Run(string? screenshot = null)
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("GUI self-test failed: " + message);
        }
        static void Reject(Action action, string message)
        {
            try { action(); }
            catch (ArgumentException) { return; }
            throw new Exception("GUI self-test failed: " + message);
        }
        string directory = Path.Combine(Path.GetTempPath(), "ErosionBake-GuiTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var window = new MainWindow();
        try
        {
            Check(window.Editors.Count == typeof(Settings).GetProperties().Length, "every JSON setting has an editor");
            Check(window.ReadSettings() == new Settings(), "GUI defaults match CLI defaults");
            if (screenshot != null)
            {
                var content = (FrameworkElement)window.Content;
                content.Measure(new Size(812, 812));
                content.Arrange(new Rect(0, 0, 812, 812));
                content.UpdateLayout();
                var bitmap = new RenderTargetBitmap(812, 812, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(screenshot);
                encoder.Save(stream);
            }
            var custom = new Settings { Strength = 0.31, Seed = int.MinValue, Octaves = 3, Gain = 0.63,
                HeightOffset = 0.12, FadeCenter = -0.123456789012345, InputOnset = 1.7, CellScale = 0.95 };
            string json = Path.Combine(directory, "preset.json");
            window.SetSettings(custom);
            SettingsFile.Write(json, window.ReadSettings());
            window.SetSettings(new());
            window.SetSettings(SettingsFile.Read(json));
            Check(window.ReadSettings() == custom, "preset round trip preserves advanced settings and numeric precision");
            window.Editors["Octaves"].Text = "2.5";
            Reject(() => window.ReadSettings(), "fractional octave rejected");
            window.SetSettings(custom);
            window.Editors["Scale"].Text = "NaN";
            Reject(() => window.ReadSettings(), "non-finite values rejected");
            File.WriteAllText(json, "{\"Strenght\":0.2}");
            try { SettingsFile.Read(json); throw new Exception("unknown JSON setting accepted"); }
            catch (System.Text.Json.JsonException) { }
            File.WriteAllText(json, "{\"Octaves\":13}");
            Reject(() => SettingsFile.Read(json), "out-of-range JSON rejected");
            string input = Path.Combine(directory, "input.png"), output = Path.Combine(directory, "output.png"), ridge = Path.Combine(directory, "ridge.png");
            float[] pixels = Enumerable.Range(0, 35).Select(i => 0.3f + i * 0.01f).ToArray();
            HeightmapIO.Write(input, pixels, 7, 5);
            var original = File.ReadAllBytes(input);
            Reject(() => BakeRequest.Create(input, input, null, false, "-1"), "input overwrite rejected");
            Reject(() => BakeRequest.Create(input, output, output.ToUpperInvariant(), false, "-1"), "colliding outputs rejected");
            Reject(() => BakeRequest.Create(input, output, null, true, "-1"), "float PNG rejected");
            Reject(() => BakeRequest.Create(input, output, null, false, "0"), "invalid worker count rejected");
            Reject(() => BakeRequest.Create(input, output, "", false, "-1"), "enabled ridge requires a path");
            var request = BakeRequest.Create(input, output, ridge, false, "2");
            // Exercise the same background-thread workflow as the Bake button.
            var result = Task.Run(() => request.Run(custom)).GetAwaiter().GetResult();
            var source = HeightmapIO.Read(input);
            var expected = Filter.Bake(source.Pixels, 7, 5, custom, true, 1);
            string reference = Path.Combine(directory, "reference.png");
            HeightmapIO.Write(reference, expected.Heights, 7, 5);
            Check(HeightmapIO.Read(output).Pixels.SequenceEqual(HeightmapIO.Read(reference).Pixels), "GUI bake matches shared CLI filter");
            Check(File.Exists(ridge) && result.Width == 7 && result.Height == 5, "height and ridge output written");
            Check(File.ReadAllBytes(input).SequenceEqual(original), "input preserved");
            var floatRequest = BakeRequest.Create(input, Path.Combine(directory, "float.tif"), null, true, "-1");
            Task.Run(() => floatRequest.Run(custom)).GetAwaiter().GetResult();
            Check(HeightmapIO.Read(floatRequest.Output).Pixels.SequenceEqual(expected.Heights), "float bake preserves numerical heights");
            string stepped = Path.Combine(directory, "stepped.tif");
            float[] steps = [0.2f, 0.2f, 0.2f, 0.2f, 52f / 255, 52f / 255, 52f / 255, 0.5f, 0.5f];
            HeightmapIO.Write(stepped, steps, steps.Length, 1, true);
            var smoothRequest = BakeRequest.Create(stepped, floatRequest.Output, null, true, "2", smoothGradients: true);
            Task.Run(() => smoothRequest.Run(new Settings { Strength = 0 })).GetAwaiter().GetResult();
            var smoothed = HeightmapIO.Read(smoothRequest.Output).Pixels;
            Check(smoothed[3] > steps[3] && smoothed[4] < steps[4], "smoothing softens a shallow height step");
            Check(smoothed[7] == steps[7] && smoothed[8] == steps[8], "smoothing keeps the sharp edge");
            Check(HeightmapIO.Read(stepped).Pixels.SequenceEqual(steps), "smoothing preserves the input file");
            Console.WriteLine("GUI self-tests passed (all settings, JSON, validation, background bake, PNG/ridge/float TIFF).");
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, recursive: true);
        }
    }
}
