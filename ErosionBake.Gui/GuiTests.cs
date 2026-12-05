using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ErosionBake.Gui;

internal static class GuiTests
{
    public static void Run(string? screenshot = null)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        static void PumpUntil(Func<bool> done)
        {
            var frame = new DispatcherFrame();
            var deadline = DateTime.UtcNow.AddSeconds(15);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => { if (done() || DateTime.UtcNow >= deadline) frame.Continue = false; };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            if (!done()) throw new Exception("GUI self-test timed out waiting for live preview.");
        }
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
            Check(window.SettingSliders.Count == window.Editors.Count, "every erosion setting has a slider");
            foreach (var (name, slider) in window.SettingSliders)
            {
                Check(slider.Value == Convert.ToDouble(typeof(Settings).GetProperty(name)!.GetValue(new Settings())),
                    name + " slider matches the default value");
                slider.Value = slider.Maximum;
                window.ReadSettings();
                Check(double.Parse(window.Editors[name].Text, System.Globalization.CultureInfo.InvariantCulture) == slider.Maximum,
                    name + " slider maximum updates numeric field");
                slider.Value = slider.Minimum;
                window.ReadSettings();
                Check(double.Parse(window.Editors[name].Text, System.Globalization.CultureInfo.InvariantCulture) == slider.Minimum,
                    name + " slider minimum is valid");
                window.SetSettings(new());
            }
            window.Editors["Strength"].Text = "0.123456789012345";
            Check(window.SettingSliders["Strength"].Value == 0.123456789012345
                && window.ReadSettings().Strength == 0.123456789012345, "typing synchronizes thumb without rounding precise values");
            window.Editors["Strength"].Text = "12.3456789";
            Check(window.SettingSliders["Strength"].Value == 1 && window.ReadSettings().Strength == 12.3456789,
                "values beyond slider range remain intact");
            window.Editors["Strength"].Text = "";
            Check(!window.SettingSliders["Strength"].IsEnabled, "incomplete numeric input disables its slider without rewriting text");
            window.Editors["Strength"].Text = "0.25";
            Check(window.SettingSliders["Strength"].IsEnabled && window.SettingSliders["Strength"].Value == 0.25,
                "slider recovers after valid numeric input");
            window.SetSettings(new());
            Check(window.ReadSmoothing().Radius == 8 && Math.Abs(window.ReadSmoothing().EdgeThreshold - 4.0 / 255) < 1e-12,
                "smoothing slider defaults match filter defaults");
            window.SmoothingRadius.Value = 24;
            window.EdgeProtection.Value = 0;
            Check(window.ReadSmoothing().Radius == 24 && window.ReadSmoothing().EdgeThreshold == 64.0 / 255,
                "sliders map to radius and height-step protection");
            window.SmoothingRadius.Value = 8;
            window.EdgeProtection.Value = 100 * (1 - Math.Log2(4) / 6);
            if (screenshot != null)
            {
                var content = (FrameworkElement)window.Content;
                content.Measure(new Size(1232, 732));
                content.Arrange(new Rect(0, 0, 1232, 732));
                content.UpdateLayout();
                var bitmap = new RenderTargetBitmap(1232, 732, 96, 96, PixelFormats.Pbgra32);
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
            Reject(() => BakeRequest.Create(input, output, null, false, "1", true, new() { Radius = -1 }), "negative radius rejected");
            Reject(() => BakeRequest.Create(input, output, null, false, "1", true, new() { EdgeThreshold = double.NaN }), "invalid edge threshold rejected");
            // Wide quantization plateaus require a larger radius, not just more output levels.
            float[] ramp = Enumerable.Range(0, 512).Select(x => (float)(0.1 + 0.12 * x / 511)).ToArray();
            float[] banded = ramp.Select(v => (float)(Math.Round(v * 255) / 255)).ToArray();
            var small = Filter.Bake(banded, 512, 1, new() { Strength = 0 }, smoothGradients: true, smoothing: new() { Radius = 2 }).Heights;
            var wide = Filter.Bake(banded, 512, 1, new() { Strength = 0 }, smoothGradients: true, smoothing: new() { Radius = 12 }).Heights;
            double Error(float[] data) => Enumerable.Range(64, 384).Average(i => Math.Pow(data[i] - ramp[i], 2));
            Check(Error(wide) < Error(small) * 0.1, "larger radius reconstructs broad shallow bands");
            var zero = Filter.Bake(banded, 512, 1, new() { Strength = 0 }, smoothGradients: true, smoothing: new() { Radius = 0 }).Heights;
            Check(zero.SequenceEqual(banded), "zero radius preserves input exactly");
            var protectedSteps = Filter.Bake(steps, steps.Length, 1, new() { Strength = 0 }, smoothGradients: true,
                smoothing: new() { EdgeThreshold = 0.001 }).Heights;
            Check(protectedSteps.SequenceEqual(steps), "strong protection retains intentional small terraces");
            var adjustableRequest = BakeRequest.Create(stepped, floatRequest.Output, null, true, "2", true, new() { Radius = 0 });
            adjustableRequest.Run(new() { Strength = 0 });
            Check(HeightmapIO.Read(floatRequest.Output).Pixels.SequenceEqual(steps), "GUI bake forwards selected smoothing options");
            var preview = Task.Run(() => SmoothingPreview.Create(input, new(), 0.25)).GetAwaiter().GetResult();
            Check(preview.Before.IsFrozen && preview.After.IsFrozen && preview.Before.PixelWidth == 7 && preview.After.PixelHeight == 5,
                "preview uses source dimensions and can cross worker threads");
            static byte[] Bytes(BitmapSource bitmap)
            {
                int stride = (bitmap.PixelWidth * bitmap.Format.BitsPerPixel + 7) / 8;
                var bytes = new byte[stride * bitmap.PixelHeight];
                bitmap.CopyPixels(bytes, stride, 0);
                return bytes;
            }
            var filesBefore = Directory.GetFiles(directory).Order().ToArray();
            var erosionPreview = Task.Run(() => ErosionPreview.Create(input, custom, false, new(), 2)).GetAwaiter().GetResult();
            Check(erosionPreview.Width == 7 && erosionPreview.Height == 5
                && erosionPreview.Min == expected.Heights.Min() && erosionPreview.Max == expected.Heights.Max(),
                "erosion preview evaluates the same source-resolution result as baking");
            Check(Bytes(erosionPreview.AfterRelief).SequenceEqual(Bytes(SmoothingPreview.Relief(expected.Heights, 7, 5, custom.HeightScale))),
                "preview shades the baked result with current height scale");
            Check(erosionPreview.BeforeRelief.IsFrozen && erosionPreview.AfterRelief.IsFrozen
                && erosionPreview.BeforeHeight.IsFrozen && erosionPreview.AfterHeight.IsFrozen,
                "erosion preview images can cross worker threads");
            var smoothing = new GradientSmoothing { Radius = 3, EdgeThreshold = 0.02 };
            var smoothPreview = Task.Run(() => ErosionPreview.Create(stepped, custom, true, smoothing, 1)).GetAwaiter().GetResult();
            var smoothExpected = Filter.Bake(steps, steps.Length, 1, custom, smoothGradients: true, smoothing: smoothing).Heights;
            Check(smoothPreview.Smoothed && smoothPreview.Min == smoothExpected.Min() && smoothPreview.Max == smoothExpected.Max()
                && Bytes(smoothPreview.AfterHeight).SequenceEqual(Bytes(ErosionPreview.Heightmap(smoothExpected, steps.Length, 1))),
                "preview includes selected smoothing before erosion");
            var unchanged = ErosionPreview.Create(input, new() { Strength = 0 }, false, new(), 1);
            Check(Bytes(unchanged.BeforeRelief).SequenceEqual(Bytes(unchanged.AfterRelief))
                && Bytes(unchanged.BeforeHeight).SequenceEqual(Bytes(unchanged.AfterHeight)), "zero strength preview preserves input");
            var clippedPreview = ErosionPreview.Create(input, new() { Strength = 100, HeightOffset = -1 }, false, new(), 1);
            Check(clippedPreview.Min < 0 && clippedPreview.Clipped > 0, "preview reports unclamped range and clipping");
            Check(Bytes(ErosionPreview.Heightmap([-0.5f, 0, 0.5f, 1, 1.5f], 5, 1)).SequenceEqual(new byte[] { 0, 0, 128, 255, 255 }),
                "height display uses fixed 0–1 range without normalization");
            var largeDisplay = ErosionPreview.Heightmap(new float[1601 * 3], 1601, 3);
            Check(largeDisplay.PixelWidth == 800 && largeDisplay.PixelHeight == 1, "display size is bounded and keeps rectangular proportions");
            Check(Directory.GetFiles(directory).Order().SequenceEqual(filesBefore) && File.ReadAllBytes(input).SequenceEqual(original),
                "erosion preview creates no files and preserves source");
            Reject(() => BakeRequest.ParseThreads("0"), "preview rejects invalid workers");
            var pane = window.Preview;
            pane.SetPreview(erosionPreview);
            Check(ReferenceEquals(pane.After.Source, erosionPreview.AfterRelief), "preview opens in shaded relief mode");
            pane.ViewMode.SelectedIndex = 1;
            Check(ReferenceEquals(pane.Before.Source, erosionPreview.BeforeHeight)
                && ReferenceEquals(pane.After.Source, erosionPreview.AfterHeight), "view selector switches both images together");
            pane.ViewMode.SelectedIndex = 0;
            window.SetSettings(custom);
            window.InputEditor.Text = input;
            var pending = window.RefreshPreviewAsync();
            Check(window.Editors["Strength"].IsEnabled, "settings remain editable while preview computes");
            window.Editors["Strength"].Text = "0";
            PumpUntil(() => pending.IsCompleted);
            pending.GetAwaiter().GetResult();
            Check(!ReferenceEquals(pane.Current, erosionPreview), "changing the source clears the previous images");
            Check(pane.Current == null, "superseded preview does not publish an outdated result");
            PumpUntil(() => pane.Current != null);
            Check(pane.Current!.Min == source.Pixels.Min() && pane.Current.Max == source.Pixels.Max(),
                "debounced auto update uses latest edited settings");
            var lastGood = pane.Current;
            window.Editors["Strength"].Text = "";
            PumpUntil(() => pane.Status.StartsWith("Preview needs attention:"));
            Check(ReferenceEquals(pane.Current, lastGood), "invalid intermediate edits preserve the previous preview and show inline guidance");
            window.Editors["Strength"].Text = "0.1";
            window.SettingSliders["Strength"].Value = 0.31;
            PumpUntil(() => pane.Current != null && !ReferenceEquals(pane.Current, lastGood));
            Check(pane.Current!.Min == expected.Heights.Min(), "slider edit updates live preview after invalid input");
            window.AutoPreview.IsChecked = false;
            lastGood = pane.Current;
            window.Editors["Strength"].Text = "0";
            Check(pane.Status.StartsWith("Auto update paused") && ReferenceEquals(lastGood, pane.Current),
                "paused auto update retains current preview while editing");
            pending = window.RefreshPreviewAsync();
            PumpUntil(() => pending.IsCompleted);
            pending.GetAwaiter().GetResult();
            Check(pane.Current!.Min == source.Pixels.Min(), "manual refresh works while auto update is paused");
            window.AutoPreview.IsChecked = true;
            using (var canceled = new CancellationTokenSource())
            {
                canceled.Cancel();
                try
                {
                    Filter.Bake(pixels, 7, 5, custom, cancellationToken: canceled.Token);
                    throw new Exception("Canceled filter accepted work.");
                }
                catch (OperationCanceledException) { }
            }
            if (screenshot != null)
            {
                string terrainPath = Path.Combine(directory, "preview-terrain.tif");
                float[] terrain = Enumerable.Range(0, 256 * 192).Select(i =>
                {
                    double x = (i % 256 - 128) / 80.0, y = (i / 256 - 96) / 65.0;
                    return (float)(0.15 + 0.65 * Math.Exp(-x * x - y * y) + 0.07 * Math.Sin(x * 4 + y * 3));
                }).ToArray();
                HeightmapIO.Write(terrainPath, terrain, 256, 192, true);
                window.SetSettings(new());
                window.InputEditor.Text = terrainPath;
                PumpUntil(() => pane.Current?.Width == 256);
                var content = (FrameworkElement)window.Content;
                content.Measure(new Size(1232, 732)); content.Arrange(new Rect(0, 0, 1232, 732)); content.UpdateLayout();
                var bitmap = new RenderTargetBitmap(1232, 732, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(screenshot))!,
                    Path.GetFileNameWithoutExtension(screenshot) + "-preview.png"));
                encoder.Save(stream);
            }
            foreach (var (width, height) in new[] { (1, 1), (1, 13), (17, 1), (7, 5) })
            {
                var constant = Enumerable.Repeat(0.3f, width * height).ToArray();
                var filtered = Filter.Bake(constant, width, height, new() { Strength = 0 }, smoothGradients: true,
                    smoothing: new() { Radius = 128 }).Heights;
                Check(filtered.SequenceEqual(constant), "large radius preserves constant tiny and rectangular rasters");
            }
            Console.WriteLine("GUI self-tests passed (all settings, JSON, validation, background bake, PNG/ridge/float TIFF, erosion preview).");
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, recursive: true);
        }
    }
}
