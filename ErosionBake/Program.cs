using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using ErosionBake;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    [STAThread]
    private static int Main(string[] args)
    {
        try { return Run(args); }
        catch (Exception e)
        {
            Console.Error.WriteLine("Error: " + (e is AggregateException a ? a.Flatten().InnerExceptions[0].Message : e.Message));
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help") || args.Contains("-h")) { Help(); return 0; }
        if (args.Length == 1 && args[0] == "--self-test") { SelfTests.Run(); return 0; }
        if (args.Length == 2 && args[0] == "--demo") { Demo(args[1]); return 0; }
        var properties = typeof(Settings).GetProperties().ToDictionary(p => Kebab(p.Name));
        var values = new Dictionary<string, string>();
        var positional = new List<string>();
        bool floating = false;
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--")) { positional.Add(arg); continue; }
            string key = arg[2..];
            if (key == "float") { floating = true; continue; }
            if (!properties.ContainsKey(key) && key is not ("settings" or "ridge" or "threads" or "save-settings"))
                throw new ArgumentException($"Unknown option {arg}. Use --help.");
            if (++i == args.Length || args[i].StartsWith("--")) throw new ArgumentException($"Missing value for {arg}.");
            if (!values.TryAdd(key, args[i])) throw new ArgumentException($"Duplicate option {arg}.");
        }
        if (positional.Count != 2) throw new ArgumentException("Provide input and output paths. Use --help for usage.");
        string input = Path.GetFullPath(positional[0]), output = Path.GetFullPath(positional[1]);
        string? ridgePath = values.TryGetValue("ridge", out var ridgeValue) ? Path.GetFullPath(ridgeValue) : null;
        string? settingsPath = values.TryGetValue("save-settings", out var saveValue) ? Path.GetFullPath(saveValue) : null;
        var writes = new[] { output, ridgePath, settingsPath }.Where(p => p != null).Cast<string>().ToArray();
        // Avoid accidentally overwriting the source image or another output.
        if (writes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != writes.Length ||
            writes.Any(p => string.Equals(p, input, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Input, height output, ridge output and saved settings must have distinct paths.");
        ValidateOutput(output, floating);
        if (ridgePath != null) ValidateOutput(ridgePath, false);
        Settings settings = values.TryGetValue("settings", out var config) ?
            JsonSerializer.Deserialize<Settings>(File.ReadAllText(config), JsonOptions) ?? throw new ArgumentException("Empty settings JSON.") : new();
        foreach (var (key, value) in values)
            if (properties.TryGetValue(key, out PropertyInfo? property))
                property.SetValue(settings, Convert.ChangeType(value, property.PropertyType, CultureInfo.InvariantCulture));
        settings.Validate();
        int threads = values.TryGetValue("threads", out var threadValue) ? int.Parse(threadValue, CultureInfo.InvariantCulture) : -1;
        if (threads != -1 && threads < 1) throw new ArgumentException("Threads must be -1 (automatic) or positive.");
        var watch = Stopwatch.StartNew();
        var image = HeightmapIO.Read(input);
        Console.WriteLine($"Baking {image.Width} x {image.Height}, {settings.Octaves} octaves on CPU...");
        var result = Filter.Bake(image.Pixels, image.Width, image.Height, settings, ridgePath != null, threads);
        long clipped = HeightmapIO.Write(output, result.Heights, image.Width, image.Height, floating);
        if (ridgePath != null) HeightmapIO.Write(ridgePath, result.Ridges!, image.Width, image.Height);
        if (settingsPath != null) File.WriteAllText(settingsPath, JsonSerializer.Serialize(settings, JsonOptions) + Environment.NewLine);
        Console.WriteLine($"Saved {output} ({watch.Elapsed.TotalSeconds:F2}s). Height range {result.Heights.Min():G6} .. {result.Heights.Max():G6}.");
        if (clipped > 0) Console.Error.WriteLine($"Clamped {clipped:N0} pixels to [0,1]. Use --float with TIFF to preserve the full height range.");
        return 0;
    }

    private static void ValidateOutput(string path, bool floating)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".png" or ".tif" or ".tiff") || (floating && ext == ".png"))
            throw new ArgumentException("Output must be PNG or TIFF; --float requires TIFF.");
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw new ArgumentException($"Output directory does not exist: {Path.GetDirectoryName(path)}");
    }

    private static string Kebab(string name) => string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "-" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    private static void Help()
    {
        Console.WriteLine("""
        CPU heightmap erosion baker (Windows, no GPU or Unreal required)
        erosion input.png output.png [options]
        erosion --demo folder
        erosion --self-test

        Input: grayscale PNG/TIFF/BMP or other Windows-supported image.
        Colour images use red. Output: 16-bit grayscale PNG/TIFF, or float TIFF.
        Dimensions and orientation are preserved. Pixel values are linear heights.

        --ridge path.png        Also write a ridge map (black creases, white ridges)
        --float                 Write 32-bit float TIFF, including out-of-range heights
        --settings path.json    Read settings; individual flags override JSON
        --save-settings file    Save the complete effective settings as JSON
        --threads N             CPU workers (-1 automatic)

        Filter options (all accept one number; defaults below):
        """);
        var defaults = new Settings();
        foreach (var property in typeof(Settings).GetProperties())
            Console.WriteLine($"  --{Kebab(property.Name),-23} {Convert.ToString(property.GetValue(defaults), CultureInfo.InvariantCulture)}");
        Console.WriteLine("\nExample: erosion drawn.png eroded.png --strength 0.3 --scale 0.12 --ridge ridges.png");
    }

    private static void Demo(string directory)
    {
        Directory.CreateDirectory(directory);
        const int width = 512, height = 384;
        var input = new float[width * height];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            double px = (x + 0.5) / width, py = (y + 0.5) / height;
            input[y * width + x] = (float)(0.4 + 0.4 * Math.Exp(-18 * ((px - 0.38) * (px - 0.38) + (py - 0.44) * (py - 0.44)))
                + 0.2 * Math.Exp(-45 * ((px - 0.7) * (px - 0.7) + (py - 0.65) * (py - 0.65))));
        }
        string source = Path.Combine(directory, "drawn.png"), output = Path.Combine(directory, "eroded.png");
        HeightmapIO.Write(source, input, width, height);
        Run([source, output, "--ridge", Path.Combine(directory, "ridges.png"), "--save-settings", Path.Combine(directory, "settings.json")]);
    }
}
